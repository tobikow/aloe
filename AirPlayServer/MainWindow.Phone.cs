using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace AirPlayServer;

// Connect iPhone: the server behind the page that the phone opens.
public partial class MainWindow
{
    private static readonly TimeSpan PhoneRetryInterval = TimeSpan.FromSeconds(3);
    // Files that arrive closer together than this share a notification.
    private static readonly TimeSpan ReceivedFilesDelay = TimeSpan.FromSeconds(2);

    private PhoneServer? phoneServer;
    private PhoneHost? phoneHost;
    private PhoneWindow? phoneWindow;
    private DispatcherTimer? phoneRetryTimer;
    private DispatcherTimer? receivedFilesTimer;
    private int receivedFiles;
    private string receivedFile = "";

    // Starts or stops the server as the settings say. A port that is taken, for
    // example by a copy of the app that is just closing, is tried again.
    private void UpdatePhoneServer()
    {
        phoneRetryTimer?.Stop();
        if (!settings.PhoneEnabled || quitting)
        {
            phoneServer?.Dispose();
            phoneServer = null;
            phoneHost?.Dispose();
            phoneHost = null;
            PhoneRow.Tag = "Off";
            phoneWindow?.ShowState(null);
            return;
        }
        string? problem = null;
        if (phoneServer == null)
        {
            phoneHost ??= new PhoneHost(this);
            try
            {
                phoneServer = new PhoneServer(phoneHost, () => settings.PhoneKey, PhoneHost.LoadPage(), settings.PhonePort);
            }
            catch (SocketException e)
            {
                App.LogError("phone", e);
                problem = $"Port {settings.PhonePort} is in use by another program. Trying again.";
                if (phoneRetryTimer == null)
                {
                    phoneRetryTimer = new DispatcherTimer { Interval = PhoneRetryInterval };
                    phoneRetryTimer.Tick += (_, _) => UpdatePhoneServer();
                }
                phoneRetryTimer.Start();
            }
        }
        if (!settings.PhoneRemote)
        {
            phoneHost?.ReleaseRemote();
        }
        PhoneRow.Tag = problem == null ? "On" : "Problem";
        phoneWindow?.ShowState(problem);
    }

    private void ShowPhoneWindow()
    {
        if (phoneWindow != null)
        {
            phoneWindow.Activate();
            return;
        }
        phoneWindow = new PhoneWindow(settings, () =>
        {
            ApplySettings();
            UpdatePhoneServer();
        })
        {
            Owner = this,
            MaxHeight = MaxDialogHeight,
        };
        phoneWindow.Closed += (_, _) => phoneWindow = null;
        phoneWindow.Show();
        UpdatePhoneServer();
    }

    private void Phone_Click(object sender, RoutedEventArgs e) => ShowPhoneWindow();

    private void OnPhoneFileReceived(string path)
    {
        if (quitting)
        {
            return;
        }
        receivedFiles++;
        receivedFile = path;
        if (receivedFilesTimer == null)
        {
            receivedFilesTimer = new DispatcherTimer { Interval = ReceivedFilesDelay };
            receivedFilesTimer.Tick += (_, _) => NotifyReceivedFiles();
        }
        receivedFilesTimer.Stop();
        receivedFilesTimer.Start();
    }

    private void NotifyReceivedFiles()
    {
        receivedFilesTimer!.Stop();
        if (!quitting)
        {
            Notify(receivedFiles == 1 ? "File received from your iPhone" : $"{receivedFiles} files received from your iPhone",
                Path.GetFileName(receivedFile), Forms.ToolTipIcon.None, receivedFile);
        }
        receivedFiles = 0;
    }

    // Called on the server's threads.
    private sealed class PhoneHost(MainWindow window) : IPhoneHost, IDisposable
    {
        private readonly RemoteInput remote = new();

        public string UploadFolder => window.settings.PhoneFolderInUse;

        public bool RemoteAllowed => window.settings.PhoneRemote;

        public static byte[] LoadPage()
        {
            using Stream page = typeof(PhoneHost).Assembly.GetManifestResourceStream("PhonePage.html")!;
            byte[] result = new byte[page.Length];
            page.ReadExactly(result);
            return result;
        }

        public void Dispose() => remote.Dispose();

        public void ReleaseRemote() => remote.Release();

        public Task<string?> GetClipboardText() => window.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                return Clipboard.GetDataObject() is IDataObject data && !IsPrivate(data)
                    ? data.GetData(DataFormats.UnicodeText) as string : null;
            }
            catch (ExternalException)
            {
                // Another program holds the clipboard.
                return null;
            }
        }).Task;

        public Task<bool> SetClipboardText(string text) => window.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch (ExternalException)
            {
                return false;
            }
        }).Task;

        public Task<bool> OpenLink(Uri link) =>
            window.Dispatcher.InvokeAsync(() => App.OpenExternal(link.AbsoluteUri)).Task;

        public void SendInput(IReadOnlyList<PhoneInput> input) => remote.Send(input);

        public void FileReceived(string path) =>
            window.Dispatcher.BeginInvoke(() => window.OnPhoneFileReceived(path));

        // Password managers mark what they copy like this.
        private static bool IsPrivate(IDataObject data) =>
            data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") ||
            data.GetDataPresent("Clipboard Viewer Ignore") ||
            data.GetData("CanIncludeInClipboardHistory") is MemoryStream { Length: >= 4 } allowed &&
                BinaryPrimitives.ReadInt32LittleEndian(allowed.ToArray()) == 0;
    }
}
