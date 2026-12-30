using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace AirPlayServer;

// Screenshots and recordings of the mirrored screen.
public partial class MainWindow
{
    private string? lastCapture;
    // The file the latest notification is about; a click on it shows the file.
    private string? balloonPath;
    // Between the user's click and the file being saved.
    private bool recording;
    private bool savingRecording;

    private async void TakeScreenshot()
    {
        try
        {
            if (!VideoShown || Native.GetPicture(out int width, out int height) is not byte[] pixels)
            {
                return;
            }
            string folder = settings.CaptureFolderInUse;
            if (!Capture.TryCreateFolder(folder, out string folderError))
            {
                ShowCaptureProblem("The screenshot could not be saved", folderError);
                return;
            }
            BitmapSource bitmap = Capture.CreateBitmap(pixels, width, height);
            bool copied = settings.CopyScreenshots && Capture.TryCopy(bitmap);
            string path = Capture.NewPath(folder, "Screenshot", ".png");
            try
            {
                await Task.Run(() => Capture.SavePng(bitmap, path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ShowCaptureProblem("The screenshot could not be saved", e.Message);
                return;
            }
            ShowCaptureResult(path, copied ? "Screenshot saved and copied" : "Screenshot saved");
        }
        catch (Exception e)
        {
            App.LogError("screenshot", e);
        }
    }

    private void ToggleRecording()
    {
        if (recording)
        {
            if (!savingRecording)
            {
                savingRecording = true;
                Native.RecordStop();
                RefreshCapture();
            }
            return;
        }
        if (!VideoShown)
        {
            return;
        }
        string folder = settings.CaptureFolderInUse;
        if (!Capture.TryCreateFolder(folder, out string error))
        {
            ShowCaptureProblem("The recording could not start", error);
            return;
        }
        if (Native.RecordStart(Capture.NewPath(folder, "Recording", ".mp4")) == 0)
        {
            return;
        }
        recording = true;
        savingRecording = false;
        CaptureResult.Visibility = Visibility.Collapsed;
        RefreshStats();
        RefreshCapture();
        // Without the panel nothing in the window says that it has started.
        if (!controlsPanelShown && !pip)
        {
            Notify("Recording started", "Press Ctrl+R to stop.", Forms.ToolTipIcon.Info);
        }
    }

    // The user stopped the recording, the session ended, or it failed.
    internal void OnRecordingFinished(string path, int files, int error)
    {
        if (quitting)
        {
            return;
        }
        recording = false;
        savingRecording = false;
        RefreshStats();
        RefreshCapture();
        if (error < 0)
        {
            string reason = Marshal.GetExceptionForHR(error)?.Message ?? $"0x{error:X8}";
            ShowCaptureProblem("The recording stopped because of an error", reason);
        }
        else if (files > 0)
        {
            ShowCaptureResult(path, files == 1 ? "Recording saved"
                : $"Recording saved in {files} files, one for each picture size");
        }
    }

    private void ShowCaptureResult(string path, string message)
    {
        if (quitting)
        {
            return;
        }
        lastCapture = path;
        CaptureText.Text = message;
        CaptureText.Style = (Style)FindResource("Description");
        CaptureText.ToolTip = path;
        ShowCaptureButton.Visibility = Visibility.Visible;
        CaptureResult.Visibility = Visibility.Visible;
        // The panel says so already when it is open in front of the user.
        if (!controlsPanelShown || !IsActive)
        {
            Notify(message, Path.GetFileName(path), Forms.ToolTipIcon.None, path);
        }
    }

    private void ShowCaptureProblem(string message, string reason)
    {
        if (quitting)
        {
            return;
        }
        lastCapture = null;
        CaptureText.Text = $"{message}. {reason}";
        CaptureText.Style = (Style)FindResource("Warning");
        CaptureText.ToolTip = null;
        ShowCaptureButton.Visibility = Visibility.Collapsed;
        CaptureResult.Visibility = Visibility.Visible;
        if (!controlsPanelShown || !IsActive)
        {
            Notify(message, reason, Forms.ToolTipIcon.Warning);
        }
    }

    private void Notify(string title, string text, Forms.ToolTipIcon icon, string? path = null)
    {
        balloonPath = path;
        tray.ShowBalloonTip(5000, title, text.Length > 0 ? text : title, icon);
    }

    private void ShowInFolder(string? path)
    {
        if (path != null && !quitting)
        {
            Capture.ShowInFolder(path);
        }
    }

    private void RefreshCapture()
    {
        TimeSpan time = TimeSpan.FromSeconds(lastStats.RecordingSeconds);
        string clock = time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
        ScreenshotButton.IsEnabled = VideoShown;
        RecordButton.IsEnabled = !savingRecording && (recording || VideoShown);
        RecordIcon.Text = recording ? "\uE71A" : "\uE7C8";
        RecordText.Text = savingRecording ? "Saving" : recording ? $"Stop  {clock}" : "Record";
        AutomationProperties.SetName(RecordButton, recording ? "Stop recording" : "Start recording");
        PipText.Text = recording ? $"Recording  {clock}" : App.ProductName;
    }

    private void Screenshot_Click(object sender, RoutedEventArgs e) => TakeScreenshot();

    private void Record_Click(object sender, RoutedEventArgs e) => ToggleRecording();

    private void ShowCapture_Click(object sender, RoutedEventArgs e) => ShowInFolder(lastCapture);
}
