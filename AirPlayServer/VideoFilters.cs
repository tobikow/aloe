using System;
using System.Collections.Generic;
using System.Globalization;

namespace AirPlayServer;

// The sliders of the filter window, in its order. The names are also the keys
// in the settings file.
internal enum VideoFilter
{
    Brightness,
    Contrast,
    Gamma,
    Shadows,
    Highlights,
    Saturation,
    Temperature,
    Tint,
    Sharpness,
    Denoise,
}

// The values match AP_INVERT_* in VideoFx.h.
internal enum InvertMode
{
    Off = 0,
    All = 1,
    Brightness = 2,
}

internal static class VideoFilters
{
    // Ranges match ApVideoFx in VideoFx.h.
    public sealed record Control(VideoFilter Filter, string Group, string Label, string Hint,
        int Min, int Max, int Default)
    {
        public string Format(int value) => Filter switch
        {
            VideoFilter.Gamma => (value / 100.0).ToString("0.00", CultureInfo.CurrentCulture),
            VideoFilter.Saturation or VideoFilter.Sharpness or VideoFilter.Denoise => $"{value}%",
            _ => $"{value:+0;-0;0}",
        };
    }

    public static readonly IReadOnlyList<Control> Controls =
    [
        new(VideoFilter.Brightness, "Light", "Brightness", "Makes the whole picture lighter or darker", -100, 100, 0),
        new(VideoFilter.Contrast, "Light", "Contrast", "The distance between dark and light", -100, 100, 0),
        new(VideoFilter.Gamma, "Light", "Gamma", "Midtones only; black and white stay", 40, 250, 100),
        new(VideoFilter.Shadows, "Light", "Shadows", "Up shows more in dark scenes", -100, 100, 0),
        new(VideoFilter.Highlights, "Light", "Highlights", "Down tames glaring bright areas", -100, 100, 0),
        new(VideoFilter.Saturation, "Color", "Saturation", "0% is black and white", 0, 200, 100),
        new(VideoFilter.Temperature, "Color", "Temperature", "Up is warmer, with less blue light", -100, 100, 0),
        new(VideoFilter.Tint, "Color", "Tint", "Down is greener, up is more magenta", -100, 100, 0),
        new(VideoFilter.Sharpness, "Detail", "Sharpness", "Crisper text and edges", 0, 100, 0),
        new(VideoFilter.Denoise, "Detail", "Noise reduction", "Smooths compression noise, keeps edges", 0, 100, 0),
    ];

    // In the order of InvertMode.
    public static readonly string[] InvertNames = ["Off", "All colors", "Brightness only"];

    public sealed record Preset(string Name, InvertMode Invert, params (VideoFilter Filter, int Value)[] Values);

    public static readonly IReadOnlyList<Preset> Presets =
    [
        new("Original", InvertMode.Off),
        new("Vivid", InvertMode.Off,
            (VideoFilter.Saturation, 130), (VideoFilter.Contrast, 10), (VideoFilter.Sharpness, 20)),
        new("Movie", InvertMode.Off,
            (VideoFilter.Contrast, 12), (VideoFilter.Highlights, -20), (VideoFilter.Temperature, 12),
            (VideoFilter.Saturation, 105)),
        new("Gaming", InvertMode.Off,
            (VideoFilter.Shadows, 40), (VideoFilter.Sharpness, 35), (VideoFilter.Saturation, 115)),
        new("Sharp text", InvertMode.Off,
            (VideoFilter.Sharpness, 60), (VideoFilter.Contrast, 10)),
        new("Weak Wi-Fi cleanup", InvertMode.Off,
            (VideoFilter.Denoise, 65), (VideoFilter.Sharpness, 25)),
        new("Night", InvertMode.Off,
            (VideoFilter.Temperature, 70), (VideoFilter.Brightness, -12), (VideoFilter.Highlights, -30)),
        new("Sepia", InvertMode.Off,
            (VideoFilter.Saturation, 0), (VideoFilter.Temperature, 50)),
        new("Black and white", InvertMode.Off,
            (VideoFilter.Saturation, 0), (VideoFilter.Contrast, 10)),
        new("Dark mode", InvertMode.Brightness),
    ];

    public static int[] DefaultValues()
    {
        int[] values = new int[Controls.Count];
        foreach (Control control in Controls)
        {
            values[(int)control.Filter] = control.Default;
        }
        return values;
    }

    public static void ApplyPreset(Settings settings, int index)
    {
        Preset preset = Presets[index];
        DefaultValues().CopyTo(settings.Filters, 0);
        foreach ((VideoFilter filter, int value) in preset.Values)
        {
            settings.Filters[(int)filter] = value;
        }
        settings.FilterInvert = preset.Invert;
        settings.FilterPreset = index;
    }

    // showOriginal leaves the colors alone for a comparison. Mirror and flip
    // stay, so that the picture does not jump.
    public static unsafe void Push(Settings settings, bool showOriginal = false)
    {
        int Value(VideoFilter filter) => settings.Filters[(int)filter];
        ApVideoFx fx = new()
        {
            Enabled = settings.FiltersEnabled && !showOriginal ? 1 : 0,
            Brightness = Value(VideoFilter.Brightness),
            Contrast = Value(VideoFilter.Contrast),
            Gamma = Value(VideoFilter.Gamma),
            Shadows = Value(VideoFilter.Shadows),
            Highlights = Value(VideoFilter.Highlights),
            Saturation = Value(VideoFilter.Saturation),
            Temperature = Value(VideoFilter.Temperature),
            Tint = Value(VideoFilter.Tint),
            Sharpness = Value(VideoFilter.Sharpness),
            Denoise = Value(VideoFilter.Denoise),
            Invert = (int)settings.FilterInvert,
            Mirror = settings.MirrorVideo ? 1 : 0,
            Flip = settings.FlipVideo ? 1 : 0,
        };
        Native.SetVideoFx(&fx);
    }
}
