using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AirPlayServer;

internal static unsafe partial class Win32
{
    public const uint WdaNone = 0x00;
    public const uint WdaExcludeFromCapture = 0x11;
    public const uint MbIconAsterisk = 0x40;
    public const int SwRestore = 9;
    public const int WmSizing = 0x0214;
    public const uint MonitorDefaultToNearest = 2;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;

    public const int WmszLeft = 1;
    public const int WmszRight = 2;
    public const int WmszTop = 3;
    public const int WmszTopLeft = 4;
    public const int WmszTopRight = 5;
    public const int WmszBottom = 6;
    public const int WmszBottomLeft = 7;
    public const int WmszBottomRight = 8;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpFrameChanged = 0x0020;
    private const int SwShowMinNoActive = 7;
    private const int WpfRestoreToMaximized = 0x0002;
    private const int GwlStyle = -16;
    private const int WsMaximizeBox = 0x00010000;
    private const int WsMinimizeBox = 0x00020000;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;

        public readonly bool Matches(Rect other)
        {
            return Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public int MinimizedX;
        public int MinimizedY;
        public int MaximizedX;
        public int MaximizedY;
        // In workspace coordinates, like the rest of a window placement.
        public Rect NormalPosition;
    }

    public const uint MouseMove = 0x0001;
    public const uint MouseLeftDown = 0x0002;
    public const uint MouseLeftUp = 0x0004;
    public const uint MouseRightDown = 0x0008;
    public const uint MouseRightUp = 0x0010;
    public const uint MouseWheel = 0x0800;
    public const uint MouseHorizontalWheel = 0x1000;
    public const uint KeyExtended = 0x0001;
    public const uint KeyUp = 0x0002;
    public const uint KeyUnicode = 0x0004;

    // INPUT, with the parts of its union that are used.
    [StructLayout(LayoutKind.Sequential)]
    public struct Input
    {
        private uint type;
        private InputUnion data;

        public static Input Mouse(uint flags, int x = 0, int y = 0, int data = 0) => new()
        {
            type = 0,
            data = new InputUnion { Mouse = new MouseInput { X = x, Y = y, Data = data, Flags = flags } },
        };

        public static Input Keyboard(ushort key, ushort scan, uint flags) => new()
        {
            type = 1,
            data = new InputUnion { Keyboard = new KeyboardInput { Key = key, Scan = scan, Flags = flags } },
        };
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;
        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public int Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    public static unsafe void Send(List<Input> input)
    {
        fixed (Input* first = CollectionsMarshal.AsSpan(input))
        {
            if (first != null)
            {
                _ = SendInput((uint)input.Count, first, sizeof(Input));
            }
        }
    }

    public static bool AreMouseButtonsSwapped() => GetSystemMetrics(SwapButtonMetric) != 0;

    private const int SwapButtonMetric = 23;

    [LibraryImport("user32.dll")]
    private static unsafe partial uint SendInput(uint count, Input* input, int size);

    private static readonly Guid DownloadsFolder = new("374DE290-123F-4565-9164-39C4925E467B");

    // Null if Windows does not know it.
    public static unsafe string? GetDownloadsFolder()
    {
        Guid id = DownloadsFolder;
        char* path = null;
        int result = SHGetKnownFolderPath(&id, 0, 0, &path);
        string? folder = result >= 0 ? new string(path) : null;
        Marshal.FreeCoTaskMem((nint)path);
        return folder;
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial int SHGetKnownFolderPath(Guid* id, uint flags, nint token, char** path);

    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const uint DwmDefaultColor = 0xFFFFFFFF;

    // Windows 10 keeps its own title bar.
    public static void ColorTitleBar(nint window, System.Windows.Media.Color background, System.Windows.Media.Color text)
    {
        static uint ToColorRef(System.Windows.Media.Color c) => (uint)(c.R | c.G << 8 | c.B << 16);
        SetTitleBar(window, ToColorRef(background), ToColorRef(text));
    }

    public static void ResetTitleBar(nint window) => SetTitleBar(window, DwmDefaultColor, DwmDefaultColor);

    private static unsafe void SetTitleBar(nint window, uint background, uint text)
    {
        _ = DwmSetWindowAttribute(window, DwmCaptionColor, &background, sizeof(uint));
        _ = DwmSetWindowAttribute(window, DwmTextColor, &text, sizeof(uint));
    }

    [LibraryImport("dwmapi.dll")]
    private static unsafe partial int DwmSetWindowAttribute(nint window, int attribute, void* value, int size);

    // Flags for RegisterApplicationRestart.
    public const uint RestartNoPatch = 4;
    public const uint RestartNoReboot = 8;

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegisterApplicationRestart(string commandLine, uint flags);

    [LibraryImport("kernel32.dll")]
    public static partial int UnregisterApplicationRestart();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowDisplayAffinity(nint window, uint affinity);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MessageBeep(uint type);

    public const uint EsDisplayRequired = 0x2;
    public const uint EsContinuous = 0x80000000;

    // Applies to the calling thread until it is called again.
    [LibraryImport("kernel32.dll")]
    public static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint window, int command);

    // False while a modal dialog or message box owned by the window is open.
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowEnabled(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint window, Rect* rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint window, Rect* rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint window, WindowPlacement* placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint window, WindowPlacement* placement);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    // The style is a 32-bit value, so these also serve 64-bit processes.
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong(nint window, int index, int value);

    public static Rect GetWorkArea(nint window)
    {
        MonitorInfo info = new() { Size = sizeof(MonitorInfo) };
        nint monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
        GetMonitorInfo(monitor, &info);
        return info.Work;
    }

    public static Rect GetWindowRect(nint window)
    {
        Rect rect;
        GetWindowRect(window, &rect);
        return rect;
    }

    public static Rect GetClientRect(nint window)
    {
        Rect rect;
        GetClientRect(window, &rect);
        return rect;
    }

    // Where the window goes when it is restored from minimized or maximized.
    public static Rect GetNormalPosition(nint window)
    {
        WindowPlacement placement = new() { Length = sizeof(WindowPlacement) };
        GetWindowPlacement(window, &placement);
        return placement.NormalPosition;
    }

    // Changes what a minimized window opens as, without showing or activating
    // it. normalPosition comes from GetNormalPosition.
    public static void SetMinimizedRestore(nint window, Rect normalPosition, bool maximized)
    {
        WindowPlacement placement = new() { Length = sizeof(WindowPlacement) };
        if (!GetWindowPlacement(window, &placement))
        {
            return;
        }
        placement.NormalPosition = normalPosition;
        placement.Flags = maximized ? WpfRestoreToMaximized : 0;
        placement.ShowCommand = SwShowMinNoActive;
        SetWindowPlacement(window, &placement);
    }

    // Moves a window that is mostly outside the desktop back onto it, for
    // example after it was put back where a monitor has since been removed.
    // A window that only overlaps an edge is left where the user put it.
    public static void KeepOnDesktop(nint window)
    {
        Rect rect = GetWindowRect(window);
        int left = GetSystemMetrics(SmXVirtualScreen);
        int top = GetSystemMetrics(SmYVirtualScreen);
        int right = left + GetSystemMetrics(SmCxVirtualScreen);
        int bottom = top + GetSystemMetrics(SmCyVirtualScreen);

        int visibleWidth = Math.Min(rect.Right, right) - Math.Max(rect.Left, left);
        int visibleHeight = Math.Min(rect.Bottom, bottom) - Math.Max(rect.Top, top);
        if (rect.Top >= top && visibleWidth >= rect.Width / 2 && visibleHeight >= rect.Height / 2)
        {
            return;
        }
        int x = Math.Max(left, Math.Min(rect.Left, right - rect.Width));
        int y = Math.Max(top, Math.Min(rect.Top, bottom - rect.Height));
        SetWindowPos(window, 0, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    // For a dialog that can be resized but, like any dialog, has no Minimize
    // or Maximize button.
    public static void RemoveMinimizeAndMaximize(nint window)
    {
        SetWindowLong(window, GwlStyle, GetWindowLong(window, GwlStyle) & ~(WsMinimizeBox | WsMaximizeBox));
        SetWindowPos(window, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }
}
