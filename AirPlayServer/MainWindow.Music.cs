using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AirPlayServer;

// Music in fullscreen: cover, track and time on a ground in the color of the cover.
public partial class MainWindow
{
    private const int CoverMaxPixels = 1200;
    // The plant that stands in for a cover: the part of the drawing it fills, and its shape.
    private static readonly Rect PlantArea = new(0, 0.04, 1, 0.96);
    private const double PlantAspect = 600 / (900 * 0.96);
    // Below the green of the plant's own ground.
    private static readonly Color GroundWithoutCover = Color.FromRgb(0x0B, 0x28, 0x1E);
    // A sender that stops reporting where it is leaves the last track's time behind.
    private const float TrackOverrunSeconds = 5;
    private static readonly TimeSpan MusicControlsIdle = TimeSpan.FromSeconds(5);
    private static readonly Duration TintDuration = new(TimeSpan.FromMilliseconds(600));

    private readonly DispatcherTimer musicIdleTimer = new() { Interval = MusicControlsIdle };
    private readonly SolidColorBrush musicGround = new(GroundWithoutCover);
    private bool musicShown;
    private bool keepingDisplayOn;
    private Point musicPointer;

    private sealed record Cover(BitmapSource Picture, Color Tint);

    private void SetUpMusic()
    {
        MusicPanel.Background = musicGround;
        musicIdleTimer.Tick += (_, _) => HideMusicControls();
        ShowCover(null);
    }

    private void UpdateMusic(bool audioOnly)
    {
        bool show = fullscreen && audioOnly && !VideoShown;
        if (show != musicShown)
        {
            musicShown = show;
            // The home screen stays below; Tab must not reach it there.
            HomePanel.IsEnabled = !show;
            MusicPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                MusicPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, FadeDuration));
                MusicPanel.Focus();
                musicPointer = Mouse.GetPosition(MusicPanel);
                ShowMusicControls();
            }
            else
            {
                musicIdleTimer.Stop();
                MusicPanel.Cursor = null;
                Focus();
            }
        }
        bool playing = lastStats.AudioPlaying != 0;
        KeepDisplayOn(show && playing);
        if (!show)
        {
            return;
        }

        MusicSenderText.Text = connectedName;
        MusicPlayGlyph.Text = playing ? "\uE769" : "\uE768";
        MusicButtons.Visibility = lastStats.RemoteControl != 0 ? Visibility.Visible : Visibility.Collapsed;

        float duration = lastStats.TrackDuration;
        float position = lastStats.TrackPosition;
        bool timed = duration > 0 && position < duration + TrackOverrunSeconds;
        MusicTime.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
        if (timed)
        {
            position = Math.Min(position, duration);
            MusicPlayedColumn.Width = new GridLength(position, GridUnitType.Star);
            MusicLeftColumn.Width = new GridLength(duration - position, GridUnitType.Star);
            MusicPositionText.Text = FormatTime(position);
            MusicDurationText.Text = FormatTime(duration);
        }
    }

    private static string FormatTime(float seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds((int)seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    private void ShowTrack()
    {
        TrackTitleText.Text = MusicTitleText.Text = trackTitle.Length > 0 ? trackTitle : "Unknown track";
        TrackDetailText.Text = trackArtist.Length > 0 && trackAlbum.Length > 0
            ? $"{trackArtist} · {trackAlbum}" : trackArtist + trackAlbum;
        TrackDetailText.Visibility = TrackDetailText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MusicArtistText.Text = trackArtist;
        MusicArtistText.Visibility = trackArtist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MusicAlbumText.Text = trackAlbum;
        MusicAlbumText.Visibility = trackAlbum.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Without a cover the plant takes its place.
    private void ShowCover(Cover? cover)
    {
        CoverImage.Source = cover?.Picture;
        MusicCoverFrame.Background = cover == null ? (Brush)FindResource("BrandField") : null;
        MusicCover.Background = cover != null
            ? new ImageBrush(cover.Picture) { Stretch = Stretch.UniformToFill }
            : new ImageBrush((ImageSource)FindResource("BrandPlant")) { Viewbox = PlantArea };
        LayOutMusic();
        musicGround.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(cover?.Tint ?? GroundWithoutCover, TintDuration));
    }

    // Any thread. The image comes from the sender.
    private static Cover? DecodeCoverArt(byte[] image)
    {
        try
        {
            int width = BitmapDecoder.Create(new MemoryStream(image), BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0].PixelWidth;
            BitmapImage bitmap = new();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = Math.Min(width, CoverMaxPixels);
            bitmap.StreamSource = new MemoryStream(image);
            bitmap.EndInit();
            // Frozen, it can be handed to the UI thread.
            bitmap.Freeze();
            return new Cover(bitmap, FindTint(bitmap));
        }
        catch (Exception)
        {
            // Whatever is wrong with the sender's image, there is just no cover.
            return null;
        }
    }

    // The average color of the cover, with strong colors counting for more than
    // gray, and dark enough for white text.
    private static Color FindTint(BitmapSource picture)
    {
        const int Side = 32;
        const double Lightness = 0.17;
        const double MaxSaturation = 0.5;
        FormatConvertedBitmap small = new(new TransformedBitmap(picture,
            new ScaleTransform((double)Side / picture.PixelWidth, (double)Side / picture.PixelHeight)),
            PixelFormats.Bgr32, null, 0);
        int stride = small.PixelWidth * 4;
        byte[] pixels = new byte[stride * small.PixelHeight];
        small.CopyPixels(pixels, stride, 0);

        double red = 0, green = 0, blue = 0, total = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            double weight = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) + 4;
            red += r * weight;
            green += g * weight;
            blue += b * weight;
            total += weight * 255;
        }
        red /= total;
        green /= total;
        blue /= total;

        double max = Math.Max(red, Math.Max(green, blue));
        double min = Math.Min(red, Math.Min(green, blue));
        double middle = (max + min) / 2;
        double chroma = max - min;
        double saturation = chroma <= 0 ? 0 : chroma / (1 - Math.Abs(2 * middle - 1));
        // Same hue, other lightness and saturation.
        double scale = chroma <= 0 ? 0 : Math.Min(saturation, MaxSaturation) * 2 * Lightness / chroma;
        byte Channel(double value) => (byte)Math.Round(Math.Clamp(Lightness + (value - middle) * scale, 0, 1) * 255);
        return Color.FromRgb(Channel(red), Channel(green), Channel(blue));
    }

    private void MusicPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LayOutMusic();
    }

    // Side by side, or one below the other on an upright screen.
    private void LayOutMusic()
    {
        double width = MusicPanel.ActualWidth;
        double height = MusicPanel.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }
        bool upright = height > width;
        double side = upright ? Math.Min(width * 0.72, height * 0.46) : Math.Min(width * 0.36, height * 0.62);
        double gap = side * 0.13;
        double title = Math.Clamp(side * 0.1, 26, 96);

        MusicLayout.Orientation = upright ? Orientation.Vertical : Orientation.Horizontal;
        MusicCoverFrame.Width = coverArt != null ? side : side * PlantAspect;
        MusicCoverFrame.Height = side;
        MusicCoverFrame.CornerRadius = new CornerRadius(side * 0.12, side * 0.015, side * 0.12, side * 0.015);
        MusicDetails.Width = upright ? side : Math.Min(width - side - gap - width * 0.14, side * 1.25);
        MusicDetails.Margin = upright ? new Thickness(0, gap, 0, 0) : new Thickness(gap, 0, 0, 0);
        MusicTitleText.FontSize = title;
        MusicTitleText.LineHeight = title * 1.15;
        MusicTitleText.MaxHeight = title * 1.15 * 3;
        MusicArtistText.FontSize = Math.Max(title * 0.5, 18);
        MusicAlbumText.FontSize = Math.Max(title * 0.36, 15);
    }

    // WPF also reports a move when only the layout has changed.
    private void MusicPanel_MouseMove(object sender, MouseEventArgs e)
    {
        Point pointer = e.GetPosition(MusicPanel);
        if (pointer != musicPointer)
        {
            musicPointer = pointer;
            ShowMusicControls();
        }
    }

    private void MusicPanel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        ShowMusicControls();
    }

    private void MusicPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleFullscreen();
        }
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        ToggleFullscreen();
    }

    private void ShowMusicControls()
    {
        MusicPanel.Cursor = null;
        FadeMusicControls(1);
        musicIdleTimer.Stop();
        musicIdleTimer.Start();
    }

    private void HideMusicControls()
    {
        if (MusicButtons.IsMouseOver || MusicTopBar.IsMouseOver)
        {
            return;
        }
        musicIdleTimer.Stop();
        MusicPanel.Cursor = Cursors.None;
        FadeMusicControls(0);
    }

    private void FadeMusicControls(double opacity)
    {
        DoubleAnimation fade = new(opacity, FadeDuration);
        MusicTopBar.BeginAnimation(OpacityProperty, fade);
        MusicButtons.BeginAnimation(OpacityProperty, fade);
    }

    private void KeepDisplayOn(bool on)
    {
        if (on != keepingDisplayOn)
        {
            keepingDisplayOn = on;
            Win32.SetThreadExecutionState(Win32.EsContinuous | (on ? Win32.EsDisplayRequired : 0));
        }
    }
}
