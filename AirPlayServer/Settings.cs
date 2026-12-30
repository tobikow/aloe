using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace AirPlayServer;

// The settings file lives under %APPDATA% (see FilePath). The one of AirPlay
// Server, from which this app comes, is copied over once.
internal sealed class Settings
{
    public const int MinReceiverWidth = 640;
    public const int MinReceiverHeight = 360;
    public const int MaxReceiverWidth = 7680;
    public const int MaxReceiverHeight = 4320;

    // What the receiver calls itself when it has no usable name.
    public const string FallbackReceiverName = "AirPlay Receiver";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "aloe";
    private const string FormerName = "AirPlayServer";

    // OverlayState values written by earlier versions.
    private const int OverlayExpanded = 0;
    private const int OverlayLauncher = 1;
    private const int OverlayHidden = 2;

    private const string FileName = "settings.ini";
    private const string FormerFileName = "airplay_settings.ini";

    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "aloe", FileName);

    private IniFile ini = null!;

    private const int DefaultPhonePort = 7010;

    public string DeviceName = "";
    public int QualityPreset = 1;
    public bool AutoFullscreenOnConnect;
    public bool MinimizeOnClose;
    public bool HideToTrayOnDisconnect;
    public bool ShowControls = true;
    public bool MatchReceiverMonitor = true;
    public int CustomWidth = 1920;
    public int CustomHeight = 1080;
    public bool ScreenCastEnabled;
    public bool ScreenCastHideInterface = true;
    public bool ScreenCastCropToVideo = true;
    public bool RequirePin;
    public bool HidePin = true;
    // The volume the user last chose; see MainWindow for the one in effect.
    public int LocalVolume = 100;
    // Every session starts at 100% instead of the quiet start below.
    public bool LockVolume = true;
    // Lets the volume sliders go up to 200%.
    public bool AllowVolumeBoost;
    public int MaxVolume => AllowVolumeBoost ? 200 : 100;
    // Shows what the device plays in the Windows media controls.
    public bool MediaControls = true;
    // Screenshots and recordings go here; empty for DefaultCaptureFolder.
    public string CaptureFolder = "";
    public bool CopyScreenshots = true;
    // Connect iPhone: a page for the phone's browser, opened with PhoneKey.
    public bool PhoneEnabled;
    public bool PhoneRemote;
    public string PhoneKey = "";
    public int PhonePort = DefaultPhonePort;
    // Files from the phone go here; empty for DefaultPhoneFolder.
    public string PhoneFolder = "";
    public bool AirDropEnabled;
    // The Wi-Fi card also connects this PC to the network.
    public bool AirDropSharesWifi;
    // How devices tell this receiver from others; 12 hexadecimal digits.
    public string AirDropServiceId = "";
    // Files that arrive go here; empty for DefaultAirDropFolder.
    public string AirDropFolder = "";
    // Accepted without asking: the checked Apple ID, and the name to show.
    public Dictionary<string, string> AirDropTrusted = [];
    public bool EqEnabled = true;
    public float PreampDb;
    public EqBand[] EqBands = AudioEffects.DefaultBands();
    public int EqPreset;
    public bool FiltersEnabled = true;
    public int FilterPreset;    // Index into VideoFilters.Presets, -1 for own values
    public int[] Filters = VideoFilters.DefaultValues();    // Indexed by VideoFilter
    public InvertMode FilterInvert;
    public bool MirrorVideo;
    public bool FlipVideo;
    // Percent: 0 is mono, 100 unchanged, 200 twice as wide.
    public int StereoWidth = 100;
    public bool Mono;
    public bool LimiterEnabled = true;
    public float LimiterCeilingDb = -0.3f;
    public bool CheckForUpdates = true;
    public bool AutoUpdate;
    public DateTimeOffset? LastUpdateCheck;
    public string IgnoredVersion = "";
    public string FailedVersion = "";
    public string UpdatedVersion = "";

    public static string DefaultCaptureFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "aloe");

    public static string DefaultPhoneFolder => Path.Combine(Win32.GetDownloadsFolder() ??
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iPhone");

    public static string DefaultAirDropFolder => Path.Combine(Win32.GetDownloadsFolder() ??
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AirDrop");

    public string AirDropFolderInUse => AirDropFolder.Length > 0 ? AirDropFolder : DefaultAirDropFolder;

    public string PhoneFolderInUse => PhoneFolder.Length > 0 ? PhoneFolder : DefaultPhoneFolder;

    public string CaptureFolderInUse => CaptureFolder.Length > 0 ? CaptureFolder : DefaultCaptureFolder;

    public static int ClampReceiverDimension(int value, int minimum, int maximum)
    {
        return Math.Clamp(value, minimum, maximum) & ~1;
    }

    public static Settings Load()
    {
        string formerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            FormerName, FormerFileName);
        if (!File.Exists(formerPath))
        {
            // Where the first versions kept it.
            formerPath = Path.Combine(AppContext.BaseDirectory, FormerFileName);
        }
        if (!File.Exists(FilePath) && File.Exists(formerPath))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(formerPath, FilePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }

        Settings settings = new() { ini = IniFile.Load(FilePath) };

        string name = settings.ReadString("General", "DeviceName", "");
        if (name.Length > 0 && Native.IsValidName(name))
        {
            settings.DeviceName = name;
        }

        int preset = settings.ReadInt("General", "QualityPreset", 1);
        if (preset >= 0 && preset <= 2)
        {
            settings.QualityPreset = preset;
        }
        settings.AutoFullscreenOnConnect = settings.ReadInt("General", "AutoFullscreenOnConnect", 0) != 0;
        settings.MinimizeOnClose = settings.ReadInt("General", "MinimizeOnClose", 0) != 0;
        settings.HideToTrayOnDisconnect = settings.ReadInt("General", "HideToTrayOnDisconnect", 0) != 0;
        settings.MatchReceiverMonitor = settings.ReadInt("Display", "MatchReceiverMonitor", 1) != 0;
        settings.CustomWidth = ClampReceiverDimension(settings.ReadInt("Display", "CustomWidth", 1920),
            MinReceiverWidth, MaxReceiverWidth);
        settings.CustomHeight = ClampReceiverDimension(settings.ReadInt("Display", "CustomHeight", 1080),
            MinReceiverHeight, MaxReceiverHeight);
        settings.ScreenCastEnabled = settings.ReadInt("ScreenCast", "Enabled", 0) != 0;
        settings.ScreenCastHideInterface = settings.ReadInt("ScreenCast", "HideInterface", 1) != 0;
        settings.ScreenCastCropToVideo = settings.ReadInt("ScreenCast", "CropToVideo", 1) != 0;
        settings.RequirePin = settings.ReadInt("Security", "RequirePin", 0) != 0;
        settings.HidePin = settings.ReadInt("Security", "HidePin", 1) != 0;
        settings.LockVolume = settings.ReadInt("Audio", "LockVolume", 1) != 0;
        settings.AllowVolumeBoost = settings.ReadInt("Audio", "VolumeBoost", 0) != 0;
        settings.LocalVolume = Math.Clamp(settings.ReadInt("Audio", "LocalVolume", 100), 0, settings.MaxVolume);
        settings.MediaControls = settings.ReadInt("Audio", "MediaControls", 1) != 0;
        string captureFolder = settings.ReadString("Capture", "Folder", "");
        settings.CaptureFolder = Path.IsPathFullyQualified(captureFolder) ? captureFolder : "";
        settings.CopyScreenshots = settings.ReadInt("Capture", "CopyScreenshots", 1) != 0;
        settings.PhoneEnabled = settings.ReadInt("Phone", "Enabled", 0) != 0;
        settings.PhoneRemote = settings.ReadInt("Phone", "Remote", 0) != 0;
        string phoneKey = settings.ReadString("Phone", "Key", "");
        settings.PhoneKey = PhoneServer.IsKey(phoneKey) ? phoneKey : PhoneServer.CreateKey();
        int phonePort = settings.ReadInt("Phone", "Port", DefaultPhonePort);
        settings.PhonePort = phonePort is >= 1024 and <= 65535 ? phonePort : DefaultPhonePort;
        string phoneFolder = settings.ReadString("Phone", "Folder", "");
        settings.PhoneFolder = Path.IsPathFullyQualified(phoneFolder) ? phoneFolder : "";
        settings.AirDropEnabled = settings.ReadInt("AirDrop", "Enabled", 0) != 0;
        settings.AirDropSharesWifi = settings.ReadInt("AirDrop", "SharesWifi", 0) != 0;
        string serviceId = settings.ReadString("AirDrop", "ServiceId", "");
        settings.AirDropServiceId = serviceId.Length == 12 && !serviceId.AsSpan().ContainsAnyExcept("0123456789abcdef")
            ? serviceId : Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        string airDropFolder = settings.ReadString("AirDrop", "Folder", "");
        settings.AirDropFolder = Path.IsPathFullyQualified(airDropFolder) ? airDropFolder : "";
        settings.AirDropTrusted = ParseTrusted(settings.ReadString("AirDrop", "Trusted", ""));
        settings.EqEnabled = settings.ReadInt("Equalizer", "Enabled", 1) != 0;
        settings.PreampDb = Math.Clamp(settings.ReadFloat("Equalizer", "PreampDb", 0f), EqBand.MinGain, EqBand.MaxGain);
        settings.EqPreset = Math.Clamp(settings.ReadInt("Equalizer", "Preset", 0), -1, AudioEffects.Presets.Count - 1);
        for (int i = 0; i < Native.EqBands; i++)
        {
            EqBand band = settings.EqBands[i];
            string prefix = $"Band{i + 1}";
            band.Type = (EqBandType)settings.ReadInt("Equalizer", prefix + "Type", (int)band.Type);
            band.Freq = settings.ReadFloat("Equalizer", prefix + "Freq", band.Freq);
            band.GainDb = settings.ReadFloat("Equalizer", prefix + "Gain", band.GainDb);
            band.Q = settings.ReadFloat("Equalizer", prefix + "Q", band.Q);
            band.Clamp();
        }
        settings.StereoWidth = Math.Clamp(settings.ReadInt("Equalizer", "StereoWidth", 100), 0, 200);
        settings.Mono = settings.ReadInt("Equalizer", "Mono", 0) != 0;
        settings.LimiterEnabled = settings.ReadInt("Equalizer", "Limiter", 1) != 0;
        settings.LimiterCeilingDb = Math.Clamp(settings.ReadFloat("Equalizer", "LimiterCeilingDb", -0.3f), -12f, 0f);
        settings.FiltersEnabled = settings.ReadInt("VideoFilters", "Enabled", 1) != 0;
        settings.FilterPreset = Math.Clamp(settings.ReadInt("VideoFilters", "Preset", 0), -1, VideoFilters.Presets.Count - 1);
        foreach (VideoFilters.Control control in VideoFilters.Controls)
        {
            settings.Filters[(int)control.Filter] = Math.Clamp(
                settings.ReadInt("VideoFilters", control.Filter.ToString(), control.Default), control.Min, control.Max);
        }
        settings.FilterInvert = (InvertMode)Math.Clamp(settings.ReadInt("VideoFilters", "Invert", 0), 0, VideoFilters.InvertNames.Length - 1);
        settings.MirrorVideo = settings.ReadInt("VideoFilters", "Mirror", 0) != 0;
        settings.FlipVideo = settings.ReadInt("VideoFilters", "Flip", 0) != 0;
        settings.CheckForUpdates = settings.ReadInt("Updates", "CheckForUpdates", 1) != 0;
        settings.AutoUpdate = settings.ReadInt("Updates", "AutoUpdate", 0) == 1;
        if (DateTimeOffset.TryParseExact(settings.ReadString("Updates", "LastCheckUtc", ""), "O",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset lastCheck))
        {
            settings.LastUpdateCheck = lastCheck;
        }
        settings.IgnoredVersion = settings.ReadString("Updates", "IgnoredVersion", "");
        settings.FailedVersion = settings.ReadString("Updates", "FailedVersion", "");
        settings.UpdatedVersion = settings.ReadString("Updates", "UpdatedVersion", "");

        // Earlier versions had a third, collapsed "launcher" state. The controls
        // panel is either shown or hidden; only an explicit hide keeps it hidden.
        // A ShowOverlay value that disagrees with OverlayState was written by an
        // older build after the newer one and wins.
        string legacyOverlay = settings.ReadString("General", "ShowOverlay", "");
        int overlayState = settings.ReadInt("General", "OverlayState", -1);
        if (overlayState < OverlayExpanded || overlayState > OverlayHidden)
        {
            overlayState = legacyOverlay.Length == 0 ? OverlayLauncher
                : ParseLegacyFlag(legacyOverlay) ? OverlayExpanded : OverlayHidden;
        }
        else if (legacyOverlay.Length > 0 &&
            ParseLegacyFlag(legacyOverlay) != (overlayState == OverlayExpanded))
        {
            overlayState = ParseLegacyFlag(legacyOverlay) ? OverlayExpanded : OverlayHidden;
        }
        settings.ShowControls = overlayState != OverlayHidden;

        if (settings.ini.LoadFailed)
        {
            // The file is there but could not be read, so these are the
            // defaults. They only replace it once the user changes one of them.
            settings.Store();
            settings.ini.MarkUnchanged();
        }
        return settings;
    }

    // Returns false with the reason if the file could not be written.
    public bool TrySave(out string error)
    {
        Store();
        try
        {
            ini.Save();
            error = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            return false;
        }
    }

    // The receiver name in effect: the saved one, or the PC name, or the name
    // the receiver itself falls back to when it cannot advertise either.
    public string ReceiverName(string hostName)
    {
        return DeviceName.Length > 0 && Native.IsValidName(DeviceName) ? DeviceName : DefaultReceiverName(hostName);
    }

    // The name used while no receiver name is set.
    public static string DefaultReceiverName(string hostName)
    {
        return hostName.Length > 0 && Native.IsValidName(hostName) ? hostName : FallbackReceiverName;
    }

    // localVolume is the volume in effect, which is not always the saved one.
    public unsafe ApConfig ToConfig(string hostName, int localVolume)
    {
        ApConfig config = new()
        {
            PinEnabled = RequirePin ? 1 : 0,
            MatchMonitor = MatchReceiverMonitor ? 1 : 0,
            CustomWidth = CustomWidth,
            CustomHeight = CustomHeight,
            Quality = QualityPreset,
            ScreenCast = ScreenCastEnabled ? 1 : 0,
            ScreenCastCrop = ScreenCastCropToVideo ? 1 : 0,
            LocalVolume = localVolume,
            MediaControls = MediaControls ? 1 : 0,
        };
        // A name the receiver accepts is never longer than this.
        byte[] name = Encoding.UTF8.GetBytes(ReceiverName(hostName));
        int length = Math.Min(name.Length, Native.NameMaxBytes);
        for (int i = 0; i < length; i++)
        {
            config.DeviceName[i] = name[i];
        }
        config.DeviceName[length] = 0;
        return config;
    }

    // Whether this exe is the one started at sign-in. An entry left behind by
    // a copy that has since moved does not count.
    public static bool QueryAutoStart()
    {
        if (Environment.ProcessPath is not string path)
        {
            return false;
        }
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string command &&
                command.StartsWith($"\"{path}\"", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // A start at sign-in that was set up under the former name goes on.
    public static void MoveAutoStart()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(FormerName) is string command)
            {
                key.DeleteValue(FormerName, false);
                // Not if it starts another copy, in a folder of its own.
                if (command.StartsWith($"\"{AppContext.BaseDirectory}", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyAutoStart(true);
                }
            }
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
        }
    }

    public static void ApplyAutoStart(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!enabled)
            {
                key.DeleteValue(RunValue, false);
            }
            else if (Environment.ProcessPath is string path)
            {
                key.SetValue(RunValue, $"\"{path}\" --tray", RegistryValueKind.String);
            }
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
        }
    }

    private void Store()
    {
        Write("General", "DeviceName", DeviceName.Length > 0 ? DeviceName : null);
        Write("Security", "RequirePin", Flag(RequirePin));
        Write("Security", "HidePin", Flag(HidePin));
        Write("Security", "PinProtected", null);
        Write("General", "QualityPreset", Number(QualityPreset));
        Write("General", "AutoFullscreenOnConnect", Flag(AutoFullscreenOnConnect));
        Write("General", "MinimizeOnClose", Flag(MinimizeOnClose));
        Write("General", "HideToTrayOnDisconnect", Flag(HideToTrayOnDisconnect));
        Write("Display", "MatchReceiverMonitor", Flag(MatchReceiverMonitor));
        Write("Display", "CustomWidth", Number(CustomWidth));
        Write("Display", "CustomHeight", Number(CustomHeight));
        Write("ScreenCast", "Enabled", Flag(ScreenCastEnabled));
        Write("ScreenCast", "HideInterface", Flag(ScreenCastHideInterface));
        Write("ScreenCast", "CropToVideo", Flag(ScreenCastCropToVideo));
        Write("General", "OverlayState", Number(ShowControls ? OverlayExpanded : OverlayHidden));
        Write("General", "ShowOverlay", Flag(ShowControls));
        Write("Audio", "LocalVolume", Number(LocalVolume));
        Write("Audio", "LockVolume", Flag(LockVolume));
        Write("Audio", "VolumeBoost", Flag(AllowVolumeBoost));
        Write("Audio", "MediaControls", Flag(MediaControls));
        Write("Capture", "Folder", CaptureFolder.Length > 0 ? CaptureFolder : null);
        Write("Capture", "CopyScreenshots", Flag(CopyScreenshots));
        Write("Phone", "Enabled", Flag(PhoneEnabled));
        Write("Phone", "Remote", Flag(PhoneRemote));
        Write("Phone", "Key", PhoneKey);
        Write("Phone", "Port", Number(PhonePort));
        Write("Phone", "Folder", PhoneFolder.Length > 0 ? PhoneFolder : null);
        Write("AirDrop", "Enabled", Flag(AirDropEnabled));
        Write("AirDrop", "SharesWifi", Flag(AirDropSharesWifi));
        Write("AirDrop", "ServiceId", AirDropServiceId);
        Write("AirDrop", "Folder", AirDropFolder.Length > 0 ? AirDropFolder : null);
        Write("AirDrop", "Trusted", AirDropTrusted.Count > 0 ? JsonSerializer.Serialize(AirDropTrusted) : null);
        Write("Equalizer", "Enabled", Flag(EqEnabled));
        Write("Equalizer", "PreampDb", Number(PreampDb));
        Write("Equalizer", "Preset", Number(EqPreset));
        for (int i = 0; i < Native.EqBands; i++)
        {
            EqBand band = EqBands[i];
            string prefix = $"Band{i + 1}";
            Write("Equalizer", prefix + "Type", Number((int)band.Type));
            Write("Equalizer", prefix + "Freq", Number(band.Freq));
            Write("Equalizer", prefix + "Gain", Number(band.GainDb));
            Write("Equalizer", prefix + "Q", Number(band.Q));
        }
        Write("Equalizer", "StereoWidth", Number(StereoWidth));
        Write("Equalizer", "Mono", Flag(Mono));
        Write("Equalizer", "Limiter", Flag(LimiterEnabled));
        Write("Equalizer", "LimiterCeilingDb", Number(LimiterCeilingDb));
        Write("VideoFilters", "Enabled", Flag(FiltersEnabled));
        Write("VideoFilters", "Preset", Number(FilterPreset));
        foreach (VideoFilters.Control control in VideoFilters.Controls)
        {
            Write("VideoFilters", control.Filter.ToString(), Number(Filters[(int)control.Filter]));
        }
        Write("VideoFilters", "Invert", Number((int)FilterInvert));
        Write("VideoFilters", "Mirror", Flag(MirrorVideo));
        Write("VideoFilters", "Flip", Flag(FlipVideo));
        Write("Updates", "CheckForUpdates", Flag(CheckForUpdates));
        Write("Updates", "AutoUpdate", Flag(AutoUpdate));
        Write("Updates", "IgnoredVersion", IgnoredVersion.Length > 0 ? IgnoredVersion : null);
        // A scheduled check must not overwrite an unreadable settings file with defaults.
        if (!ini.LoadFailed)
        {
            Write("Updates", "LastCheckUtc", LastUpdateCheck?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            Write("Updates", "FailedVersion", FailedVersion.Length > 0 ? FailedVersion : null);
            Write("Updates", "UpdatedVersion", UpdatedVersion.Length > 0 ? UpdatedVersion : null);
        }
    }

    private static Dictionary<string, string> ParseTrusted(string json)
    {
        try
        {
            return json.Length > 0 ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool ParseLegacyFlag(string value)
    {
        return TryParseNumber(value, out int number) && number != 0;
    }

    private static string Flag(bool value) => value ? "1" : "0";

    // The file holds plain digits whatever the regional settings are.
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private float ReadFloat(string section, string key, float fallback)
    {
        return float.TryParse(ini.Get(section, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            && float.IsFinite(value) ? value : fallback;
    }

    private static bool TryParseNumber(string? text, out int value)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private string ReadString(string section, string key, string fallback)
    {
        return ini.Get(section, key) ?? fallback;
    }

    private int ReadInt(string section, string key, int fallback)
    {
        return TryParseNumber(ini.Get(section, key), out int value) ? value : fallback;
    }

    private void Write(string section, string key, string? value)
    {
        ini.Set(section, key, value);
    }
}
