using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AirPlayServer;

// Files for screenshots and recordings.
internal static class Capture
{
    // A path that is not taken, such as "Screenshot 2026-12-19 183005.png".
    public static string NewPath(string folder, string kind, string extension)
    {
        string name = $"{kind} {DateTime.Now:yyyy-MM-dd HHmmss}";
        string path = Path.Combine(folder, name + extension);
        for (int i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name}-{i}{extension}");
        }
        return path;
    }

    public static bool TryCreateFolder(string folder, out string error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            error = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = e.Message;
            return false;
        }
    }

    public static BitmapSource CreateBitmap(byte[] pixels, int width, int height)
    {
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    // Goes to a temporary name first, so a full disk leaves no broken picture.
    public static void SavePng(BitmapSource bitmap, string path)
    {
        string temporary = path + ".tmp";
        try
        {
            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = new(temporary, FileMode.Create))
            {
                encoder.Save(stream);
            }
            File.Move(temporary, path);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    // False while another program holds the clipboard.
    public static bool TryCopy(BitmapSource bitmap)
    {
        try
        {
            Clipboard.SetImage(bitmap);
            return true;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

    public static void ShowInFolder(string path)
    {
        if (!File.Exists(path))
        {
            App.OpenExternal(Path.GetDirectoryName(path)!);
            return;
        }
        ProcessStartInfo start = new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"");
        Process.Start(start)?.Dispose();
    }
}
