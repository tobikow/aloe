using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace AirPlayServer;

internal enum AirDropStatus
{
    Off,
    NotInstalled,
    Outdated,
    CardUnsupported,
    // NekoDrop's own app is open and does the job itself.
    OtherClient,
    NoService,
    Starting,
    Ready,
    Problem,
}

// AirDrop: keeps the engine and the radio running as long as it is turned on,
// asks about files that arrive and says when they are there.
public partial class MainWindow
{
    // Also how soon an engine that ended is started again.
    private static readonly TimeSpan AirDropCheckInterval = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, AirDropRequestWindow> airDropRequests = [];
    private readonly Dictionary<string, AirDropOffer> airDropOffers = [];
    private readonly DispatcherTimer airDropTimer = new() { Interval = AirDropCheckInterval };
    private AirDropEngine? airDropEngine;
    private AirDropRadio? airDropRadio;
    private AirDropRadioState? airDropRadioState;
    private AirDropWindow? airDropWindow;
    private bool airDropReceiving;
    private bool airDropClientRunning;

    // Name and folder the engine was last told about.
    private (string Name, string Folder) airDropConfiguration;

    private void StartAirDrop()
    {
        airDropTimer.Tick += (_, _) => UpdateAirDrop();
        UpdateAirDrop();
    }

    // Starts and stops whatever the settings and the state of the PC call for.
    // Runs again and again, so nothing that goes wrong once stays wrong.
    private void UpdateAirDrop()
    {
        airDropTimer.IsEnabled = settings.AirDropEnabled && !quitting;
        bool possible = airDropTimer.IsEnabled && AirDropSetup.IsInstalled && !AirDropSetup.IsCardUnsupported;
        airDropClientRunning = possible && AirDropSetup.IsClientRunning();

        if (possible && !airDropClientRunning)
        {
            airDropRadio ??= new AirDropRadio(AirDropMode, state => Dispatcher.BeginInvoke(() => OnAirDropRadio(state)));
            airDropRadio.SetMode(AirDropMode);
            if (airDropEngine == null)
            {
                StartAirDropEngine();
            }
            else if (airDropConfiguration != AirDropConfiguration && TryCreateAirDropFolder())
            {
                airDropConfiguration = AirDropConfiguration;
                airDropEngine.Configure(airDropConfiguration.Name, airDropConfiguration.Folder);
            }
        }
        else
        {
            StopAirDropEngine();
            if (airDropRadio != null && !quitting && !airDropClientRunning)
            {
                // Turned off, or removed.
                airDropRadio.SetMode(AirDropRadio.Off);
            }
            airDropRadio?.Dispose();
            airDropRadio = null;
            airDropRadioState = null;
        }
        ShowAirDropState();
    }

    // pause gives the Wi-Fi card back to Windows. Not when Windows ends: the
    // service then has the radio ready before anybody has signed in.
    private void EndAirDrop(bool pause)
    {
        airDropTimer.Stop();
        airDropWindow?.Close();
        StopAirDropEngine();
        if (pause)
        {
            airDropRadio?.Pause();
        }
        airDropRadio?.Dispose();
        airDropRadio = null;
    }

    private string AirDropMode => settings.AirDropSharesWifi ? AirDropRadio.Concurrent : AirDropRadio.Dedicated;

    private (string Name, string Folder) AirDropConfiguration =>
        (settings.ReceiverName(hostName), settings.AirDropFolderInUse);

    private bool TryCreateAirDropFolder() => Capture.TryCreateFolder(settings.AirDropFolderInUse, out _);

    private void ShowAirDropState()
    {
        AirDropRow.Tag = GetAirDropStatus() switch
        {
            AirDropStatus.Ready => "On",
            AirDropStatus.Off or AirDropStatus.CardUnsupported => "Off",
            AirDropStatus.NotInstalled => "Set up",
            AirDropStatus.Outdated => "Update",
            AirDropStatus.OtherClient => "In NekoDrop",
            AirDropStatus.Problem => "Problem",
            _ => "Starting",
        };
        airDropWindow?.ShowState(GetAirDropStatus(), airDropRadioState?.Detail ?? "", settings.ReceiverName(hostName));
    }

    private AirDropStatus GetAirDropStatus()
    {
        if (!AirDropSetup.IsInstalled)
        {
            return AirDropStatus.NotInstalled;
        }
        if (AirDropSetup.IsCardUnsupported)
        {
            return AirDropStatus.CardUnsupported;
        }
        if (AirDropSetup.IsOutdated)
        {
            return AirDropStatus.Outdated;
        }
        if (!settings.AirDropEnabled)
        {
            return AirDropStatus.Off;
        }
        if (airDropClientRunning)
        {
            return AirDropStatus.OtherClient;
        }
        return airDropRadioState switch
        {
            null => AirDropStatus.NoService,
            { State: "error" } => AirDropStatus.Problem,
            { State: "on" } when airDropReceiving => AirDropStatus.Ready,
            _ => AirDropStatus.Starting,
        };
    }

    private void StartAirDropEngine()
    {
        if (!TryCreateAirDropFolder())
        {
            return;
        }
        airDropConfiguration = AirDropConfiguration;
        try
        {
            AirDropEngine engine = null!;
            engine = new AirDropEngine(AirDropSetup.EnginePath,
                AirDropEngine.Arguments(airDropConfiguration.Name, airDropConfiguration.Folder), settings.AirDropServiceId,
                e => Dispatcher.BeginInvoke(() => OnAirDropEvent(engine, e)));
            airDropEngine = engine;
            engine.Finished.ContinueWith(_ => Dispatcher.BeginInvoke(() =>
            {
                if (airDropEngine == engine)
                {
                    StopAirDropEngine();
                }
            }), TaskScheduler.Default);
            if (airDropWindow != null)
            {
                engine.Look(true);
            }
        }
        catch (Win32Exception e)
        {
            // Tried again by the timer, for example after an update of it.
            App.LogError("airdrop", e);
        }
    }

    private void StopAirDropEngine()
    {
        airDropEngine?.Dispose();
        airDropEngine = null;
        airDropReceiving = false;
        foreach (AirDropRequestWindow request in airDropRequests.Values.ToArray())
        {
            request.CloseRetired();
        }
        airDropOffers.Clear();
        airDropWindow?.ClearDevices();
    }

    private void OnAirDropRadio(AirDropRadioState? state)
    {
        if (airDropRadio != null && !quitting)
        {
            airDropRadioState = state;
            ShowAirDropState();
        }
    }

    private void OnAirDropEvent(AirDropEngine engine, AirDropEvent e)
    {
        if (engine != airDropEngine || quitting)
        {
            return;
        }
        switch (e)
        {
            case AirDropReceiving receiving:
                airDropReceiving = receiving.On;
                ShowAirDropState();
                break;
            case AirDropOffer offer:
                OnAirDropOffer(offer);
                break;
            case AirDropAnswered { Accepted: false } answered:
                EndAirDropOffer(answered.Id);
                break;
            case AirDropProgress progress:
                airDropRequests.GetValueOrDefault(progress.Id)?.ShowProgress(progress.Done, progress.Total);
                break;
            case AirDropStored stored:
                OnAirDropStored(stored);
                break;
            case AirDropLost lost:
                string sender = airDropOffers.GetValueOrDefault(lost.Id)?.Sender ?? "The device";
                bool cancelledHere = airDropRequests.GetValueOrDefault(lost.Id)?.Cancelled == true;
                EndAirDropOffer(lost.Id);
                if (!cancelledHere)
                {
                    Notify("The AirDrop transfer did not finish", $"From {sender}. Try sending it again.", Forms.ToolTipIcon.Warning);
                }
                break;
            default:
                airDropWindow?.OnEvent(e);
                break;
        }
    }

    private void OnAirDropOffer(AirDropOffer offer)
    {
        airDropOffers[offer.Id] = offer;
        if (offer.Account != null && settings.AirDropTrusted.ContainsKey(offer.Account))
        {
            airDropEngine?.Answer(offer.Id, true);
            return;
        }
        AirDropRequestWindow window = new(offer, (accept, always) =>
        {
            if (accept && always && offer.Account != null)
            {
                settings.AirDropTrusted[offer.Account] = offer.Sender;
                ApplySettings();
                airDropWindow?.ShowSettings();
            }
            airDropEngine?.Answer(offer.Id, accept);
            // Accepting a link is asking for it to be opened, as on a Mac.
            if (accept && offer.Files.Count == 0 && offer.Links.Count > 0)
            {
                App.OpenExternal(offer.Links[0].AbsoluteUri);
            }
        }, () => airDropEngine?.Cancel(offer.Id), airDropRequests.Count);
        airDropRequests[offer.Id] = window;
        window.Closed += (_, _) => airDropRequests.Remove(offer.Id);
        window.Show();
    }

    private void OnAirDropStored(AirDropStored stored)
    {
        string sender = airDropOffers.GetValueOrDefault(stored.Id)?.Sender ?? "an Apple device";
        EndAirDropOffer(stored.Id);
        if (stored.Names.Count > 0)
        {
            string text = stored.Names.Count == 1 ? stored.Names[0] : $"{stored.Names[0]} and {stored.Names.Count - 1} more";
            Notify($"Received from {sender}", text, Forms.ToolTipIcon.None, Path.Combine(stored.Folder, stored.Names[0]));
        }
    }

    private void EndAirDropOffer(string id)
    {
        airDropOffers.Remove(id);
        airDropRequests.GetValueOrDefault(id)?.CloseRetired();
    }

    private void ShowAirDropWindow()
    {
        if (airDropWindow != null)
        {
            airDropWindow.Activate();
            return;
        }
        airDropWindow = new AirDropWindow(settings, ApplyAirDropSettings, InstallAirDrop)
        {
            Owner = this,
            MaxHeight = MaxDialogHeight,
        };
        airDropWindow.SendRequested += (id, device, files) => airDropEngine?.Send(id, device, files);
        airDropWindow.CancelRequested += id => airDropEngine?.Cancel(id);
        airDropWindow.Closed += (_, _) =>
        {
            airDropWindow = null;
            airDropEngine?.Look(false);
        };
        airDropWindow.Show();
        airDropEngine?.Look(true);
        UpdateAirDrop();
    }

    private void ApplyAirDropSettings()
    {
        ApplySettings();
        UpdateAirDrop();
    }

    // The reason if it did not work, or null.
    private async Task<string?> InstallAirDrop(IProgress<double> progress, CancellationToken cancellation)
    {
        // An update replaces the engine's file.
        settings.AirDropEnabled = false;
        ApplyAirDropSettings();
        try
        {
            if (await AirDropSetup.InstallAsync(progress, cancellation) == AirDropSetupResult.Declined)
            {
                return "Windows was not allowed to install it.";
            }
        }
        catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or
            UnauthorizedAccessException or OperationCanceledException)
        {
            App.LogError("airdrop", e);
            return e is OperationCanceledException ? "The download was cancelled." : e.Message;
        }
        if (!AirDropSetup.IsCardUnsupported)
        {
            settings.AirDropSharesWifi = !IsOnlineByCable();
            settings.AirDropEnabled = true;
        }
        ApplyAirDropSettings();
        return null;
    }

    private static bool IsOnlineByCable() => NetworkInterface.GetAllNetworkInterfaces().Any(i =>
        i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType == NetworkInterfaceType.Ethernet &&
        i.GetIPProperties().GatewayAddresses.Count > 0);

    private void AirDrop_Click(object sender, RoutedEventArgs e) => ShowAirDropWindow();
}
