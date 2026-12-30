using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace AirPlayServer;

// Sets AirDrop up, turns it on and off, and sends files. Changes apply while
// you make them, like the rest of the settings.
public partial class AirDropWindow : Window
{
    private const string RestorePointSettings = "SystemPropertiesProtection.exe";

    private readonly Settings settings;
    private readonly Action applySettings;
    private readonly Func<IProgress<double>, CancellationToken, Task<string?>> install;
    private readonly CancellationTokenSource closed = new();
    private readonly ObservableCollection<Device> devices = [];
    private IReadOnlyList<string> files = [];
    private bool installing;
    private bool suppressEvents = true;

    internal AirDropWindow(Settings settings, Action applySettings,
        Func<IProgress<double>, CancellationToken, Task<string?>> install)
    {
        this.settings = settings;
        this.applySettings = applySettings;
        this.install = install;
        InitializeComponent();
        DeviceList.ItemsSource = devices;
        ShowSettings();
        ShowFiles([]);
    }

    // The transfer's own ID, the device and the files.
    internal event Action<string, string, IReadOnlyList<string>>? SendRequested;
    internal event Action<string>? CancelRequested;

    internal void ShowSettings()
    {
        suppressEvents = true;
        EnabledCheck.IsChecked = settings.AirDropEnabled;
        WifiCombo.SelectedIndex = settings.AirDropSharesWifi ? 1 : 0;
        FolderText.Text = settings.AirDropFolderInUse;
        TrustedText.Text = settings.AirDropTrusted.Count > 0 ? string.Join(", ", settings.AirDropTrusted.Values)
            : "Nobody. Choose Always accept when a device sends something.";
        ForgetButton.IsEnabled = settings.AirDropTrusted.Count > 0;
        suppressEvents = false;
    }

    internal void ShowState(AirDropStatus status, string detail, string deviceName)
    {
        bool setup = installing || status is AirDropStatus.NotInstalled or AirDropStatus.Outdated;
        SetupCard.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        MainPanel.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        EnabledCheck.IsEnabled = !setup && status != AirDropStatus.CardUnsupported;
        SetupTitle.Text = status == AirDropStatus.Outdated ? "Update NekoDrop" : "Set up AirDrop";
        if (!installing)
        {
            InstallButton.Content = status == AirDropStatus.Outdated ? "Update" : "Install";
        }
        (string text, string description, string brush) = status switch
        {
            AirDropStatus.Ready => ("Ready", $"Devices nearby see this PC as {deviceName}.",
                "SystemFillColorSuccessBrush"),
            AirDropStatus.Starting => ("Starting", detail, "SystemFillColorCautionBrush"),
            AirDropStatus.NoService => ("Waiting for the NekoDrop service", "If this stays, restart the PC.", "SystemFillColorCautionBrush"),
            AirDropStatus.OtherClient => ("NekoDrop is open", "It handles AirDrop itself. Quit it to use AirDrop here.", "SystemFillColorCautionBrush"),
            AirDropStatus.CardUnsupported => ("This Wi-Fi card cannot do AirDrop", "NekoDrop has no driver for it.", "SystemFillColorCriticalBrush"),
            AirDropStatus.Problem => ("The Wi-Fi card could not be started", detail, "SystemFillColorCriticalBrush"),
            _ => ("Off", "Other devices do not see this PC.", "TextFillColorDisabledBrush"),
        };
        StatusText.Text = text;
        StatusDetail.Text = description;
        StatusDetail.Visibility = description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusDot.SetResourceReference(Shape.FillProperty, brush);
        NoDevices.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ClearDevices()
    {
        devices.Clear();
        NoDevices.Visibility = Visibility.Visible;
    }

    internal void OnEvent(AirDropEvent e)
    {
        switch (e)
        {
            case AirDropPeer peer when devices.FirstOrDefault(d => d.Id == peer.Id) is Device known:
                known.Name = peer.Name;
                known.Gone = false;
                known.Refresh();
                break;
            case AirDropPeer peer:
                devices.Add(new Device(peer.Id) { Name = peer.Name, HasFiles = files.Count > 0 });
                break;
            case AirDropPeerGone gone when devices.FirstOrDefault(d => d.Id == gone.Id) is Device lost:
                // One that is being sent to stays until that has ended.
                lost.Gone = true;
                RemoveIfGone(lost);
                break;
            case AirDropSend send when devices.FirstOrDefault(d => d.Transfer == send.Id) is Device target:
                target.Show(send);
                RemoveIfGone(target);
                break;
        }
        NoDevices.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.RemoveMinimizeAndMaximize(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        // Only a download is given up; a setup that runs is not.
        closed.Cancel();
        base.OnClosed(e);
    }

    private void RemoveIfGone(Device device)
    {
        if (device.Gone && device.Transfer == null)
        {
            devices.Remove(device);
        }
    }

    private void ShowFiles(IReadOnlyList<string> chosen)
    {
        files = chosen;
        FilesText.Text = files.Count switch
        {
            0 => "No files chosen",
            1 => Path.GetFileName(files[0]),
            _ => $"{Path.GetFileName(files[0])} and {files.Count - 1} more",
        };
        FilesHint.Text = files.Count == 0 ? "Choose files, or drop them on this window." : "Now choose the device.";
        foreach (Device device in devices)
        {
            device.HasFiles = files.Count > 0;
            device.Refresh();
        }
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (!suppressEvents)
        {
            settings.AirDropEnabled = EnabledCheck.IsChecked == true;
            applySettings();
        }
    }

    private void Wifi_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!suppressEvents)
        {
            settings.AirDropSharesWifi = WifiCombo.SelectedIndex == 1;
            applySettings();
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        installing = true;
        InstallButton.IsEnabled = false;
        InstallButton.Content = "Downloading";
        InstallProblem.Visibility = Visibility.Collapsed;
        InstallProgress.Visibility = Visibility.Visible;
        Progress<double> progress = new(part =>
        {
            InstallProgress.Value = part;
            if (part >= 1)
            {
                InstallProgress.IsIndeterminate = true;
                InstallButton.Content = "Installing";
            }
        });
        string? problem;
        try
        {
            problem = await install(progress, closed.Token);
        }
        finally
        {
            installing = false;
        }
        InstallButton.IsEnabled = true;
        InstallProgress.IsIndeterminate = false;
        InstallProgress.Visibility = Visibility.Hidden;
        InstallProblem.Text = problem ?? "";
        InstallProblem.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
        ShowSettings();
        // Also shows the state that has been reached.
        applySettings();
    }

    private void RestorePoint_Click(object sender, RoutedEventArgs e) =>
        App.OpenExternal(Path.Combine(Environment.SystemDirectory, RestorePointSettings));

    private void Project_Click(object sender, RoutedEventArgs e) => App.OpenExternal(AirDropSetup.ProjectUrl);

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new() { Title = "Send with AirDrop", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
        {
            ShowFiles(dialog.FileNames);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = MainPanel.IsVisible && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (MainPanel.IsVisible && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } dropped)
        {
            ShowFiles(dropped);
        }
    }

    private void Device_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Device device)
        {
            return;
        }
        if (device.Transfer != null)
        {
            CancelRequested?.Invoke(device.Transfer);
            return;
        }
        device.Transfer = Guid.NewGuid().ToString("N");
        device.Show(new AirDropSend(device.Transfer, "asking", 0, 0, ""));
        SendRequested?.Invoke(device.Transfer, device.Id, files);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = settings.AirDropFolderInUse;
        if (!Capture.TryCreateFolder(folder, out string error) || !App.OpenExternal(folder))
        {
            MessageBox.Show(this, $"The folder could not be opened:\n{folder}\n\n{error}".TrimEnd(),
                App.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        OpenFolderDialog dialog = new()
        {
            Title = "Save received files to",
            InitialDirectory = Directory.Exists(settings.AirDropFolderInUse) ? settings.AirDropFolderInUse : "",
        };
        if (dialog.ShowDialog(this) == true)
        {
            settings.AirDropFolder = dialog.FolderName == Settings.DefaultAirDropFolder ? "" : dialog.FolderName;
            ShowSettings();
            applySettings();
        }
    }

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        settings.AirDropTrusted.Clear();
        ShowSettings();
        applySettings();
    }

    private sealed class Device(string id) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Id => id;
        public string Name { get; set; } = "";
        public string Status { get; private set; } = "Nearby";
        public bool HasFiles { get; set; }
        public bool Gone { get; set; }
        // What is being sent to it, or null.
        public string? Transfer { get; set; }
        public string Action => Transfer != null ? "Cancel" : "Send";
        public string ActionName => Transfer != null ? $"Cancel sending to {Name}" : $"Send to {Name}";
        public bool CanAct => Transfer != null || HasFiles;

        public void Show(AirDropSend send)
        {
            (Status, bool ended) = send.State switch
            {
                "asking" => ("Waiting for an answer", false),
                "sending" => (send.Total > 0 ? $"Sending, {100 * send.Done / send.Total}%" : "Sending", false),
                "finishing" => ("Finishing", false),
                "sent" => ("Sent", true),
                "declined" or "refused" => ("Declined", true),
                "cancelled" => ("Cancelled", true),
                "failed" => (send.Reason is "gone" or "unreachable"
                    ? "The device did not answer. Unlock it and try again." : "That did not work. Try again.", true),
                _ => (Status, false),
            };
            if (ended)
            {
                Transfer = null;
            }
            Refresh();
        }

        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
