using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>
/// Emits keyboard / mouse events with SendInput. Events are queued and sent from a worker
/// thread, so the engine never calls SendInput from inside a low-level hook callback.
/// Keys are sent as scan codes, which games read more reliably than virtual-key codes.
/// </summary>
public sealed unsafe class SendInputInjector : IOutputInjector, IDisposable
{
    /// <summary>Marker placed in dwExtraInfo so our own hooks can recognise (and ignore) our events.</summary>
    public const nuint Signature = 0x50464721; // "PFG!"

    private readonly BlockingCollection<Native.INPUT> _queue = new();
    private readonly Thread _worker;

    public SendInputInjector()
    {
        _worker = new Thread(Run) { IsBackground = true, Name = "PadForge SendInput", Priority = ThreadPriority.Highest };
        _worker.Start();
    }

    public void KeyDown(VirtualKey key) => _queue.Add(Keyboard(key, up: false));
    public void KeyUp(VirtualKey key) => _queue.Add(Keyboard(key, up: true));
    public void MouseDown(MouseButton button) => _queue.Add(Mouse(button, up: false));
    public void MouseUp(MouseButton button)
    {
        if (button is MouseButton.WheelUp or MouseButton.WheelDown) return; // a notch has no release
        _queue.Add(Mouse(button, up: true));
    }

    public void MouseMove(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        _queue.Add(new Native.INPUT
        {
            type = Native.INPUT_MOUSE,
            u = new Native.INPUTUNION
            {
                mi = new Native.MOUSEINPUT { dx = dx, dy = dy, dwFlags = Native.MOUSEEVENTF_MOVE, dwExtraInfo = Signature },
            },
        });
    }

    private void Run()
    {
        var size = Marshal.SizeOf<Native.INPUT>();
        foreach (var input in _queue.GetConsumingEnumerable())
        {
            var copy = input;
            Native.SendInput(1, &copy, size);
        }
    }

    private static Native.INPUT Keyboard(VirtualKey key, bool up)
    {
        var scan = Native.MapVirtualKeyW((uint)key, Native.MAPVK_VK_TO_VSC_EX);
        var flags = up ? Native.KEYEVENTF_KEYUP : 0u;
        ushort vk = (ushort)key;
        if (scan != 0)
        {
            flags |= Native.KEYEVENTF_SCANCODE;
            if ((scan & 0xFF00) is 0xE000 or 0xE100) flags |= Native.KEYEVENTF_EXTENDEDKEY;
            vk = 0;
        }
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            u = new Native.INPUTUNION
            {
                ki = new Native.KEYBDINPUT { wVk = vk, wScan = (ushort)(scan & 0xFF), dwFlags = flags, dwExtraInfo = Signature },
            },
        };
    }

    private static Native.INPUT Mouse(MouseButton button, bool up)
    {
        uint flags, data = 0;
        switch (button)
        {
            case MouseButton.Left: flags = up ? Native.MOUSEEVENTF_LEFTUP : Native.MOUSEEVENTF_LEFTDOWN; break;
            case MouseButton.Right: flags = up ? Native.MOUSEEVENTF_RIGHTUP : Native.MOUSEEVENTF_RIGHTDOWN; break;
            case MouseButton.Middle: flags = up ? Native.MOUSEEVENTF_MIDDLEUP : Native.MOUSEEVENTF_MIDDLEDOWN; break;
            case MouseButton.X1: flags = up ? Native.MOUSEEVENTF_XUP : Native.MOUSEEVENTF_XDOWN; data = Native.XBUTTON1; break;
            case MouseButton.WheelUp: flags = Native.MOUSEEVENTF_WHEEL; data = 120; break;
            case MouseButton.WheelDown: flags = Native.MOUSEEVENTF_WHEEL; data = unchecked((uint)-120); break;
            default: flags = up ? Native.MOUSEEVENTF_XUP : Native.MOUSEEVENTF_XDOWN; data = Native.XBUTTON2; break;
        }
        return new Native.INPUT
        {
            type = Native.INPUT_MOUSE,
            u = new Native.INPUTUNION { mi = new Native.MOUSEINPUT { mouseData = data, dwFlags = flags, dwExtraInfo = Signature } },
        };
    }

    /// <summary>Waits until every queued event has been sent (used on shutdown so key-ups are not lost).</summary>
    public void Flush(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (_queue.Count > 0 && DateTime.UtcNow < deadline) Thread.Sleep(1);
        Thread.Sleep(5);
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _worker.Join(500);
    }
}
