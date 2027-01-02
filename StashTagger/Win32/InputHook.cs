using System.ComponentModel;
using System.Runtime.InteropServices;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>
/// Low-level mouse and keyboard hooks on their own thread, so a busy UI never delays the user's input.
/// The callbacks only consult the trigger state and post the action elsewhere.
/// </summary>
internal sealed class InputHook : IDisposable
{
    private volatile TriggerState _state;
    private readonly Func<bool> _gameForeground;
    private readonly Action<TriggerAction, Point> _post;
    private volatile IReadOnlySet<int> _closeKeys;
    private readonly Action<Keys> _closing;
    private readonly Action<Point, bool> _clicked;
    private readonly Action _leaving; // some key or button went to the game; which one isn't passed on
    private readonly HashSet<int> _closeKeysDown = []; // a held key repeats, but closes only one thing
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private ApplicationContext? _context;
    private Control? _marshal;
    private Exception? _failure;

    public InputHook(TriggerState state, Func<bool> gameForeground, Action<TriggerAction, Point> post,
        IReadOnlySet<int> closeKeys, Action<Keys> closing, Action<Point, bool> clicked, Action leaving)
    {
        (_closeKeys, _closing, _clicked, _leaving) = (closeKeys, closing, clicked, leaving);
        (_state, _gameForeground, _post) = (state, gameForeground, post);
        _thread = new Thread(Run) { IsBackground = true, Name = "input hooks" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
        if (_failure != null) throw _failure;
    }

    /// <summary>Other keys from now on.</summary>
    public void Use(TriggerState state, IReadOnlySet<int> closeKeys) => (_state, _closeKeys) = (state, closeKeys);

    private void Run()
    {
        Native.HookProc keyboard = Keyboard, mouse = Mouse;
        var module = Native.GetModuleHandle(null);
        var k = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyboard, module, 0);
        var m = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouse, module, 0);
        try
        {
            if (k == IntPtr.Zero || m == IntPtr.Zero)
            {
                _failure = new Win32Exception(Marshal.GetLastWin32Error(), "Couldn't install the input hooks");
                return;
            }
            _context = new ApplicationContext();
            _marshal = new Control();
            _marshal.CreateControl();
            _ = _marshal.Handle;
            _ready.Set();
            Application.Run(_context);
        }
        finally
        {
            Native.UnhookWindowsHookEx(k);
            Native.UnhookWindowsHookEx(m);
            GC.KeepAlive(keyboard);
            GC.KeepAlive(mouse);
            _ready.Set();
        }
    }

    private long _altSeen = long.MinValue / 2;

    private static bool Held(Keys key) => (Native.GetAsyncKeyState((int)key) & 0x8000) != 0;

    /// <summary>Is the user's finger on Alt? A copy lets go of it for Windows and the game, but the next press may still be meant with it.</summary>
    private bool Alt => Held(Keys.Menu) || Environment.TickCount64 - _altSeen < 5000;

    private IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var data = Marshal.PtrToStructure<Native.KbdHook>(lParam);
            var injected = (data.Flags & Native.LLKHF_INJECTED) != 0;
            var message = (int)wParam;
            if (!injected && (Keys)data.VkCode is Keys.LMenu or Keys.RMenu or Keys.Menu) // held down, it keeps repeating
                _altSeen = message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN ? Environment.TickCount64 : long.MinValue / 2;
            if (message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
            {
                var (swallow, action) = _state.Down((int)data.VkCode, injected, _gameForeground(), Held(Keys.ShiftKey), Held(Keys.ControlKey), Alt);
                if (action is { } a)
                {
                    Native.GetCursorPos(out var at);
                    _post(a, at);
                }
                if (swallow) return 1;
                // A key already down is only repeating: one held for voice chat, say. With the Windows key it isn't for the game.
                if (!injected && InputCodes.MayLeave((int)data.VkCode) && !Held((Keys)data.VkCode) && !Held(Keys.LWin) && !Held(Keys.RWin) && _gameForeground()) _leaving();
                if (!injected && _closeKeys.Contains((int)data.VkCode) && _closeKeysDown.Add((int)data.VkCode) && _gameForeground())
                    _closing((Keys)data.VkCode);
            }
            else if (message is Native.WM_KEYUP or Native.WM_SYSKEYUP)
            {
                if (!injected) _closeKeysDown.Remove((int)data.VkCode);
                if (_state.Up((int)data.VkCode, injected)) return 1;
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
    {
        var message = (int)wParam;
        if (code >= 0 && message == Native.WM_LBUTTONDOWN && _gameForeground())
            _clicked(Marshal.PtrToStructure<Native.MouseHook>(lParam).Pt, TriggerState.OpensMarket(Held(Keys.ShiftKey), Held(Keys.ControlKey), Alt)); // never swallowed
        if (code >= 0 && message == Native.WM_RBUTTONDOWN && _gameForeground()) _leaving();
        if (code >= 0 && message is Native.WM_XBUTTONDOWN or Native.WM_XBUTTONUP or Native.WM_MBUTTONDOWN or Native.WM_MBUTTONUP)
        {
            var data = Marshal.PtrToStructure<Native.MouseHook>(lParam);
            var injected = (data.Flags & Native.LLMHF_INJECTED) != 0;
            var button = message is Native.WM_MBUTTONDOWN or Native.WM_MBUTTONUP ? (int)Keys.MButton
                : (data.MouseData >> 16) == 1 ? (int)Keys.XButton1 : (int)Keys.XButton2;
            if (message is Native.WM_XBUTTONDOWN or Native.WM_MBUTTONDOWN)
            {
                var (swallow, action) = _state.Down(button, injected, _gameForeground(), Held(Keys.ShiftKey), Held(Keys.ControlKey), Alt);
                if (action is { } a) _post(a, data.Pt);
                if (swallow) return 1;
                if (!injected && _gameForeground()) _leaving();
            }
            else if (_state.Up(button, injected))
                return 1;
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_marshal is { IsHandleCreated: true }) _marshal.BeginInvoke(() => _context?.ExitThread());
        _thread.Join(1000);
    }
}
