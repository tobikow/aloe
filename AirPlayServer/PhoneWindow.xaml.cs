using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AirPlayServer;

// Changes apply while you make them, like the rest of the settings.
public partial class PhoneWindow : Window
{
    private const int QuietZone = 4;
    private const int ModuleSize = 6;

    private readonly Settings settings;
    private readonly Action applySettings;
    private bool suppressEvents = true;

    internal PhoneWindow(Settings settings, Action applySettings)
    {
        this.settings = settings;
        this.applySettings = applySettings;
        InitializeComponent();

        EnabledCheck.IsChecked = settings.PhoneEnabled;
        RemoteCheck.IsChecked = settings.PhoneRemote;
        FolderText.Text = settings.PhoneFolderInUse;
        foreach (string address in GetAddresses())
        {
            AddressCombo.Items.Add(address);
        }
        AddressCombo.SelectedIndex = 0;
        suppressEvents = false;
        ShowCode();
    }

    private string Link => CreateLink((string)AddressCombo.SelectedItem);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.RemoveMinimizeAndMaximize(new WindowInteropHelper(this).Handle);
    }

    // problem is null if the server runs or is off.
    internal void ShowState(string? problem)
    {
        ConnectPanel.Visibility = settings.PhoneEnabled && problem == null ? Visibility.Visible : Visibility.Collapsed;
        ProblemText.Text = problem ?? "";
        ProblemText.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
    }

    // Addresses of this PC in the local network, those with a router first,
    // and its name, which phones look up with Bonjour.
    private List<string> GetAddresses()
    {
        List<string> result = [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(i => i.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(p => p.UnicastAddresses)
            .Where(a => PhoneServer.IsLocal(a.Address))
            .Select(a => a.Address.ToString())];
        string name = Environment.MachineName.ToLowerInvariant() + ".local";
        if (name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') && CreateLink(name).Length <= QrCode.MaxBytes)
        {
            result.Add(name);
        }
        if (result.Count == 0)
        {
            // Not connected to anything.
            result.Add("127.0.0.1");
        }
        return result;
    }

    private string CreateLink(string address) => $"http://{address}:{settings.PhonePort}/#{settings.PhoneKey}";

    private void ShowCode()
    {
        bool[,] modules = QrCode.Encode(Link);
        int count = modules.GetLength(0);
        int size = count + 2 * QuietZone;
        byte[] pixels = new byte[size * size];
        Array.Fill(pixels, byte.MaxValue);
        for (int row = 0; row < count; row++)
        {
            for (int column = 0; column < count; column++)
            {
                if (modules[row, column])
                {
                    pixels[(row + QuietZone) * size + column + QuietZone] = 0;
                }
            }
        }
        CodeImage.Source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        CodeImage.Width = size * ModuleSize;
        CodeImage.Height = size * ModuleSize;
        CopyButton.Content = "Copy link";
    }

    // Not Click, which Narrator does not cause.
    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (suppressEvents)
        {
            return;
        }
        settings.PhoneEnabled = EnabledCheck.IsChecked == true;
        settings.PhoneRemote = RemoteCheck.IsChecked == true;
        applySettings();
    }

    private void Address_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!suppressEvents)
        {
            ShowCode();
        }
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetDataObject(Link, true);
            CopyButton.Content = "Copied";
        }
        catch (ExternalException)
        {
            CopyButton.Content = "Try again";
        }
    }

    private void NewCode_Click(object sender, RoutedEventArgs e)
    {
        settings.PhoneKey = PhoneServer.CreateKey();
        applySettings();
        ShowCode();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = settings.PhoneFolderInUse;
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
            InitialDirectory = Directory.Exists(settings.PhoneFolderInUse) ? settings.PhoneFolderInUse : "",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        settings.PhoneFolder = dialog.FolderName == Settings.DefaultPhoneFolder ? "" : dialog.FolderName;
        FolderText.Text = settings.PhoneFolderInUse;
        applySettings();
    }
}
