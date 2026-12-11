using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PadForge.Core.Engine;
using PadForge.Core.Model;

namespace PadForge.Windows;

/// <summary>
/// Dedicated thread with a message loop that owns:
/// <list type="bullet">
/// <item>low-level keyboard and mouse hooks (WH_KEYBOARD_LL / WH_MOUSE_LL): they observe every
/// physical key and button and can swallow them when the profile asks for blocking;</item>
/// <item>a message-only window registered for Raw Input, which gives true relative mouse
/// motion (unaffected by pointer acceleration or screen edges) for the mouse-to-stick feature.</item>
/// </list>
/// When mouse movement is blocked, the hook swallows the motion, which also stops Raw Input;
/// motion is then measured in the hook from the attempted cursor position instead.
/// </summary>
public sealed unsafe class InputHookThread : IDisposable
{
    private const string WindowClass = "PadForge.RawInputSink";

    private readonly RemapEngine _engine;
    private readonly Stopwatch _clock;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();

    // Delegates kept in fields so the GC never collects them while native code holds them.
    private readonly Native.HookProc _keyboardProc;
    private readonly Native.HookProc _mouseProc;
    private readonly Native.WndProc _wndProc;

    private nint _keyboardHook, _mouseHook, _window;
    private uint _threadId;
    private Exception? _startError;

    public InputHookThread(RemapEngine engine, Stopwatch clock)
    {
        _engine = engine;
        _clock = clock;
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
        _wndProc = WindowProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "PadForge input hooks", Priority = ThreadPriority.Highest };
    }

    public void Start()
    {
        _thread.Start();
        _ready.Wait();
        if (_startError is not null) throw _startError;
    }

    private void Run()
    {
        try
        {
            _threadId = Native.GetCurrentThreadId();
            var module = Native.GetModuleHandleW(null);

            _keyboardHook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_keyboardHook == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "Impossible d'installer le hook clavier");
            _mouseHook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _mouseProc, module, 0);
            if (_mouseHook == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "Impossible d'installer le hook souris");

            CreateRawInputWindow(module);
        }
        catch (Exception ex)
        {
            _startError = ex;
            Cleanup();
            _ready.Set();
            return;
        }

        _ready.Set();

        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            Native.DispatchMessageW(msg);
        }

        Cleanup();
    }

    private void CreateRawInputWindow(nint module)
    {
        var wc = new Native.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = module,
            lpszClassName = WindowClass,
        };
        Native.RegisterClassExW(wc); // may already exist after a restart of the host: ignore
        _window = Native.CreateWindowExW(0, WindowClass, "PadForge", 0, 0, 0, 0, 0, Native.HWND_MESSAGE, 0, module, 0);
        if (_window == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "Impossible de créer la fenêtre Raw Input");

        var devices = new[]
        {
            new Native.RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x02, dwFlags = Native.RIDEV_INPUTSINK, hwndTarget = _window },
        };
        if (!Native.RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Impossible d'enregistrer la souris en Raw Input");
    }

    private void Cleanup()
    {
        if (_keyboardHook != 0) { Native.UnhookWindowsHookEx(_keyboardHook); _keyboardHook = 0; }
        if (_mouseHook != 0) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = 0; }
        if (_window != 0) { Native.DestroyWindow(_window); _window = 0; }
    }

    private nint KeyboardProc(int nCode, nuint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var data = (Native.KBDLLHOOKSTRUCT*)lParam;
                if (data->dwExtraInfo != SendInputInjector.Signature)
                {
                    var msg = (int)wParam;
                    var down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
                    if (down || msg is Native.WM_KEYUP or Native.WM_SYSKEYUP)
                    {
                        if (_engine.OnKey((VirtualKey)data->vkCode, down)) return 1;
                    }
                }
            }
            catch
            {
                // Never let an exception escape a hook callback: Windows would unhook us.
            }
        }
        return Native.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private nint MouseProc(int nCode, nuint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var data = (Native.MSLLHOOKSTRUCT*)lParam;
                if (data->dwExtraInfo != SendInputInjector.Signature && HandleMouse((int)wParam, data)) return 1;
            }
            catch
            {
                // see KeyboardProc
            }
        }
        return Native.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private bool HandleMouse(int msg, Native.MSLLHOOKSTRUCT* data)
    {
        switch (msg)
        {
            case Native.WM_MOUSEMOVE:
                if ((data->flags & Native.LLMHF_INJECTED) != 0 || !_engine.ShouldBlockMouseMovement) return false;
                Native.GetCursorPos(out var cursor);
                return _engine.OnMouseMove(data->pt.X - cursor.X, data->pt.Y - cursor.Y, _clock.Elapsed);
            case Native.WM_LBUTTONDOWN: return _engine.OnMouseButton(MouseButton.Left, true);
            case Native.WM_LBUTTONUP: return _engine.OnMouseButton(MouseButton.Left, false);
            case Native.WM_RBUTTONDOWN: return _engine.OnMouseButton(MouseButton.Right, true);
            case Native.WM_RBUTTONUP: return _engine.OnMouseButton(MouseButton.Right, false);
            case Native.WM_MBUTTONDOWN: return _engine.OnMouseButton(MouseButton.Middle, true);
            case Native.WM_MBUTTONUP: return _engine.OnMouseButton(MouseButton.Middle, false);
            case Native.WM_XBUTTONDOWN:
            case Native.WM_XBUTTONUP:
                var button = (data->mouseData >> 16) == Native.XBUTTON1 ? MouseButton.X1 : MouseButton.X2;
                return _engine.OnMouseButton(button, msg == Native.WM_XBUTTONDOWN);
            default:
                return false;
        }
    }

    private nint WindowProc(nint hWnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == Native.WM_INPUT)
        {
            try
            {
                ReadRawMouse(lParam);
            }
            catch
            {
                // ignore malformed packets
            }
        }
        return Native.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ReadRawMouse(nint handle)
    {
        if (_engine.ShouldBlockMouseMovement || !_engine.UsesMouseStick) return;

        Native.RAWINPUTMOUSE raw;
        uint size = (uint)sizeof(Native.RAWINPUTMOUSE);
        var read = Native.GetRawInputData(handle, Native.RID_INPUT, &raw, ref size, (uint)sizeof(Native.RAWINPUTHEADER));
        if (read == uint.MaxValue || raw.header.dwType != Native.RIM_TYPEMOUSE) return;
        // injected motion (SendInput) has no device: skip it when it may be our own stick → cursor output
        if (raw.header.hDevice == 0 && _engine.UsesPadMouse) return;
        if ((raw.mouse.usFlags & Native.MOUSE_MOVE_ABSOLUTE) != 0) return; // tablets / remote desktop
        if (raw.mouse.lLastX == 0 && raw.mouse.lLastY == 0) return;

        _engine.OnMouseMove(raw.mouse.lLastX, raw.mouse.lLastY, _clock.Elapsed);
    }

    public void Dispose()
    {
        if (_threadId != 0 && _thread.IsAlive)
        {
            Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
            _thread.Join(1000);
        }
        _ready.Dispose();
    }
}
