using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Threading;

// AirPlayCore.dll and the system DLLs are never looked for in the current
// directory. Applies to every platform invoke in this assembly.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories | DllImportSearchPath.AssemblyDirectory)]

namespace AirPlayServer;

// Mirrors AirPlayCore.h. Keep field order and types identical.
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ApConfig
{
    public fixed byte DeviceName[256];
    public int PinEnabled;
    public int MatchMonitor;
    public int CustomWidth;
    public int CustomHeight;
    public int Quality;
    public int ScreenCast;
    public int ScreenCastCrop;
    public int LocalVolume;
    public int MediaControls;
}

// Mirrors ApEqBand and ApAudioFx in AudioFx.h. Keep field order and types identical.
[StructLayout(LayoutKind.Sequential)]
internal struct ApEqBand
{
    public int Type;
    public float Freq;
    public float GainDb;
    public float Q;
}

[InlineArray(Native.EqBands)]
internal struct ApEqBands
{
#pragma warning disable CS0169 // The element of an inline array is reached through the indexer.
    private ApEqBand element;
#pragma warning restore CS0169
}

[StructLayout(LayoutKind.Sequential)]
internal struct ApAudioFx
{
    public int EqEnabled;
    public float PreampDb;
    public ApEqBands Bands;
    public float StereoWidth;
    public int Mono;
    public int LimiterEnabled;
    public float LimiterCeilingDb;
}

// Mirrors ApVideoFx in VideoFx.h. Keep field order and types identical.
[StructLayout(LayoutKind.Sequential)]
internal struct ApVideoFx
{
    public int Enabled;
    public int Brightness;
    public int Contrast;
    public int Gamma;
    public int Shadows;
    public int Highlights;
    public int Saturation;
    public int Temperature;
    public int Tint;
    public int Sharpness;
    public int Denoise;
    public int Invert;
    public int Mirror;
    public int Flip;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ApCallbacks
{
    public delegate* unmanaged[Cdecl]<int, byte*, void> ConnectionChanged;
    public delegate* unmanaged[Cdecl]<int, int, void> VideoSizeChanged;
    public delegate* unmanaged[Cdecl]<int, byte*, byte*, void> PinRequest;
    public delegate* unmanaged[Cdecl]<int, void> PinClosed;
    public delegate* unmanaged[Cdecl]<int, int, void> KeyDown;
    public delegate* unmanaged[Cdecl]<void> DoubleClick;
    public delegate* unmanaged[Cdecl]<byte*, byte*, byte*, void> TrackInfoChanged;
    public delegate* unmanaged[Cdecl]<byte*, int, void> CoverArtChanged;
    public delegate* unmanaged[Cdecl]<int, void> SenderPausedChanged;
    public delegate* unmanaged[Cdecl]<char*, int, int, void> RecordingFinished;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct ApStats
{
    public ulong TotalFrames;
    public ulong DroppedFrames;
    public ulong TotalBytes;
    public fixed float SourceFpsHistory[Native.HistorySize];
    public fixed float DisplayFpsHistory[Native.HistorySize];
    public fixed float FrameTimeHistory[Native.HistorySize];
    public fixed float LatencyHistory[Native.HistorySize];
    public fixed float BitrateHistory[Native.HistorySize];
    public fixed float AudioQueueHistory[Native.HistorySize];
    public int HistoryIndex;
    public float SourceFps;
    public float DisplayFps;
    public float FrameTimeMs;
    public float LatencyMs;
    public float BitrateMbps;
    public float TargetFps;
    public int VideoWidth;
    public int VideoHeight;
    public int AudioUnderruns;
    public int AudioDropped;
    public int AudioQueueSize;
    public float ConnectionSeconds;
    public float Zoom;
    public int Rotation;
    public int CleanFeedReady;
    public int ServerState;
    public float SenderVolume;
    public float InputLevel;
    public int AudioStreamRate;
    public int AudioDeviceRate;
    public fixed byte Renderer[32];
    public int RemoteControl;
    public int ServerError;
    public int Recording;
    public float RecordingSeconds;
    public int AudioPlaying;
    public float TrackPosition;
    public float TrackDuration;
}

internal static unsafe partial class Native
{
    private const string Core = "AirPlayCore";

    public const int HistorySize = 30;

    public const int ModCtrl = 1;
    public const int ModShift = 2;
    public const int ModAlt = 4;

    public const int ServerOffline = 0;
    public const int ServerRunning = 1;
    public const int ServerStarting = 2;

    public const int ServerErrorNone = 0;
    public const int ServerErrorBonjour = 1;
    public const int ServerErrorPortInUse = 2;
    public const int ServerErrorOther = 3;

    public const int BonjourMissing = 1;
    public const int BonjourStopped = 2;
    public const int BonjourStartFailed = 3;

    public const int NameMaxBytes = 50;
    public const int EqBands = 7;
    public const int CoverArtMaxBytes = 8 * 1024 * 1024;

    [LibraryImport(Core, EntryPoint = "ap_debug_start", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int DebugStart(string commandLine, byte* pathOut, int pathOutSize);

    [LibraryImport(Core, EntryPoint = "ap_debug_write", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void DebugWrite(string category, string text);

    [LibraryImport(Core, EntryPoint = "ap_check_bonjour")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int CheckBonjour(uint* error);

    [LibraryImport(Core, EntryPoint = "ap_is_receiver_name_valid", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int IsReceiverNameValid(string name);

    [LibraryImport(Core, EntryPoint = "ap_get_monitor_size")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void GetMonitorSize(nint window, int* width, int* height);

    [LibraryImport(Core, EntryPoint = "ap_start")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Start(nint topLevel, ApCallbacks* callbacks, ApConfig* config);

    [LibraryImport(Core, EntryPoint = "ap_get_view")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nint GetView();

    [LibraryImport(Core, EntryPoint = "ap_set_config")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void SetConfig(ApConfig* config);

    [LibraryImport(Core, EntryPoint = "ap_rotate")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int Rotate();

    [LibraryImport(Core, EntryPoint = "ap_reset_view")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void ResetView();

    [LibraryImport(Core, EntryPoint = "ap_restart_receiver")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void RestartReceiver();

    [LibraryImport(Core, EntryPoint = "ap_disconnect")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void Disconnect();

    [LibraryImport(Core, EntryPoint = "ap_remote_command", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void RemoteCommand(string command);

    [LibraryImport(Core, EntryPoint = "ap_set_capture_privacy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void SetCapturePrivacy(int enabled);

    [LibraryImport(Core, EntryPoint = "ap_set_now_playing", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void SetNowPlaying(string title, string artist, string album, byte[]? cover, int coverSize);

    [LibraryImport(Core, EntryPoint = "ap_get_picture")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int GetPicture(byte* pixels, int capacity, int* width, int* height);

    [LibraryImport(Core, EntryPoint = "ap_record_start", StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int RecordStart(string path);

    [LibraryImport(Core, EntryPoint = "ap_record_stop")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void RecordStop();

    [LibraryImport(Core, EntryPoint = "ap_get_stats")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void GetStats(ApStats* stats);

    [LibraryImport(Core, EntryPoint = "ap_pin_answer")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int PinAnswer(int generation, int allow);

    [LibraryImport(Core, EntryPoint = "ap_pin_dismiss")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void PinDismiss(int generation);

    [LibraryImport(Core, EntryPoint = "ap_update_if_idle")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int UpdateIfIdle(uint idleMs, int beginShutdown);

    [LibraryImport(Core, EntryPoint = "ap_set_audio_fx")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void SetAudioFx(ApAudioFx* fx);

    [LibraryImport(Core, EntryPoint = "ap_set_video_fx")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void SetVideoFx(ApVideoFx* fx);

    [LibraryImport(Core, EntryPoint = "ap_stop")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void Stop();

    public static bool IsValidName(string name) => IsReceiverNameValid(name) != 0;

    // The current picture as BGRA rows without padding, or null without one.
    public static byte[]? GetPicture(out int width, out int height)
    {
        byte[] pixels = [];
        fixed (int* w = &width, h = &height)
        {
            while (true)
            {
                int result;
                fixed (byte* target = pixels)
                {
                    result = GetPicture(target, pixels.Length, w, h);
                }
                if (result >= 0)
                {
                    return result > 0 ? pixels : null;
                }
                // Too small: the first time, and if the size changed since.
                pixels = new byte[width * height * 4];
            }
        }
    }

    public static ApStats GetStats()
    {
        ApStats stats;
        GetStats(&stats);
        return stats;
    }
}

// AirPlayCore calls these on its own threads. They only copy the arguments and
// queue the work on the UI thread; blocking here could deadlock the receiver.
internal static unsafe class NativeCallbacks
{
    private static Dispatcher? dispatcher;
    private static MainWindow? window;

    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static ApCallbacks Create(MainWindow target)
    {
        window = target;
        dispatcher = target.Dispatcher;
        return new ApCallbacks
        {
            ConnectionChanged = &OnConnectionChanged,
            VideoSizeChanged = &OnVideoSizeChanged,
            PinRequest = &OnPinRequest,
            PinClosed = &OnPinClosed,
            KeyDown = &OnKeyDown,
            DoubleClick = &OnDoubleClick,
            TrackInfoChanged = &OnTrackInfoChanged,
            CoverArtChanged = &OnCoverArtChanged,
            SenderPausedChanged = &OnSenderPausedChanged,
            RecordingFinished = &OnRecordingFinished,
        };
    }

    private static void Post(Action<MainWindow> action)
    {
        MainWindow? target = window;
        if (target != null)
        {
            dispatcher?.BeginInvoke(() => action(target));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnConnectionChanged(int connected, byte* deviceName)
    {
        string name = Marshal.PtrToStringUTF8((nint)deviceName) ?? "";
        Post(w => w.OnConnectionChanged(connected != 0, name));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnVideoSizeChanged(int width, int height)
    {
        Post(w => w.OnVideoSizeChanged(width, height));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPinRequest(int generation, byte* remoteAddress, byte* pin)
    {
        string remote = Marshal.PtrToStringUTF8((nint)remoteAddress) ?? "";
        string code = Marshal.PtrToStringUTF8((nint)pin) ?? "";
        Post(w => w.OnPinRequest(generation, remote, code));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnPinClosed(int generation)
    {
        Post(w => w.OnPinClosed(generation));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyDown(int virtualKey, int modifiers)
    {
        Post(w => w.HandleShortcut(virtualKey,
            (modifiers & Native.ModCtrl) != 0,
            (modifiers & Native.ModShift) != 0,
            (modifiers & Native.ModAlt) != 0));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDoubleClick()
    {
        Post(w => w.ToggleFullscreen());
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnTrackInfoChanged(byte* title, byte* artist, byte* album)
    {
        string titleText = Marshal.PtrToStringUTF8((nint)title) ?? "";
        string artistText = Marshal.PtrToStringUTF8((nint)artist) ?? "";
        string albumText = Marshal.PtrToStringUTF8((nint)album) ?? "";
        Post(w => w.OnTrackInfoChanged(titleText, artistText, albumText));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCoverArtChanged(byte* data, int size)
    {
        // The bytes come from the sender. Only a JPEG or PNG of a sane size is
        // copied; it is decoded later, off this thread and off the UI thread.
        if (data == null || size <= 0 || size > Native.CoverArtMaxBytes)
        {
            return;
        }
        ReadOnlySpan<byte> bytes = new(data, size);
        if (!bytes.StartsWith(JpegSignature) && !bytes.StartsWith(PngSignature))
        {
            return;
        }
        byte[] image = bytes.ToArray();
        Post(w => w.OnCoverArtChanged(image));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSenderPausedChanged(int paused)
    {
        Post(w => w.OnSenderPausedChanged(paused != 0));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnRecordingFinished(char* path, int files, int error)
    {
        string file = new(path);
        Post(w => w.OnRecordingFinished(file, files, error));
    }
}
