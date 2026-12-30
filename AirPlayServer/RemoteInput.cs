using System;
using System.Collections.Generic;
using System.Threading;

namespace AirPlayServer;

// Plays the phone's remote control as mouse and keyboard input. Windows keeps
// it away from programs that run as administrator and from the lock screen.
internal sealed class RemoteInput : IDisposable
{
    // A button the phone holds is let go if the phone is not heard of for this
    // long; otherwise a lost connection would leave the PC dragging.
    private static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, (ushort Key, bool Extended)> Keys = new()
    {
        ["escape"] = (0x1B, false),
        ["tab"] = (0x09, false),
        ["backspace"] = (0x08, false),
        ["enter"] = (0x0D, false),
        ["left"] = (0x25, true),
        ["up"] = (0x26, true),
        ["right"] = (0x27, true),
        ["down"] = (0x28, true),
        ["mute"] = (0xAD, true),
        ["volumedown"] = (0xAE, true),
        ["volumeup"] = (0xAF, true),
        ["next"] = (0xB0, true),
        ["previous"] = (0xB1, true),
        ["playpause"] = (0xB3, true),
    };

    private readonly Lock sync = new();
    private readonly Timer holdTimer;
    private bool leftHeld;
    private bool rightHeld;

    public RemoteInput()
    {
        holdTimer = new Timer(_ => Release());
    }

    public void Dispose()
    {
        holdTimer.Dispose();
        Release();
    }

    // Unknown actions are skipped; a newer page may know more of them.
    public void Send(IReadOnlyList<PhoneInput> events)
    {
        List<Win32.Input> input = [];
        lock (sync)
        {
            foreach (PhoneInput item in events)
            {
                switch (item.Type)
                {
                    case "move":
                        input.Add(Win32.Input.Mouse(Win32.MouseMove, item.X, item.Y));
                        break;
                    case "scroll":
                        if (item.Y != 0)
                        {
                            input.Add(Win32.Input.Mouse(Win32.MouseWheel, data: item.Y));
                        }
                        if (item.X != 0)
                        {
                            input.Add(Win32.Input.Mouse(Win32.MouseHorizontalWheel, data: -item.X));
                        }
                        break;
                    case "down" or "up" when item.Value is "left" or "right":
                        AddButton(input, item.Value == "left", item.Type == "down");
                        break;
                    case "key" when Keys.TryGetValue(item.Value, out (ushort Key, bool Extended) key):
                        uint flags = key.Extended ? Win32.KeyExtended : 0;
                        input.Add(Win32.Input.Keyboard(key.Key, 0, flags));
                        input.Add(Win32.Input.Keyboard(key.Key, 0, flags | Win32.KeyUp));
                        break;
                    case "text":
                        foreach (char c in item.Value)
                        {
                            input.Add(Win32.Input.Keyboard(0, c, Win32.KeyUnicode));
                            input.Add(Win32.Input.Keyboard(0, c, Win32.KeyUnicode | Win32.KeyUp));
                        }
                        break;
                }
            }
            Win32.Send(input);
            holdTimer.Change(leftHeld || rightHeld ? HoldTimeout : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    // With swapped buttons, left is still the one that clicks.
    private void AddButton(List<Win32.Input> input, bool left, bool down)
    {
        ref bool held = ref left ? ref leftHeld : ref rightHeld;
        if (held == down)
        {
            return;
        }
        held = down;
        bool physicalLeft = left != Win32.AreMouseButtonsSwapped();
        input.Add(Win32.Input.Mouse(physicalLeft
            ? down ? Win32.MouseLeftDown : Win32.MouseLeftUp
            : down ? Win32.MouseRightDown : Win32.MouseRightUp));
    }

    // Lets go of the buttons the phone holds.
    public void Release()
    {
        List<Win32.Input> input = [];
        lock (sync)
        {
            AddButton(input, true, false);
            AddButton(input, false, false);
            Win32.Send(input);
        }
    }
}
