using JarvisLite.Platform.Windows;

namespace JarvisLite.Platform.Input;

/// <summary>
/// A low-level keyboard hook (<c>WH_KEYBOARD_LL</c>) used only to let Esc cancel an in-progress voice
/// capture. It is <b>observe-only</b>: it always forwards the key via <c>CallNextHookEx</c>, so it
/// never swallows Esc from the foreground app — pressing Esc still does whatever it normally does, and
/// additionally cancels the capture while armed. The hook runs on its own message-loop thread
/// (mirrors <see cref="HotkeyService"/>); it is installed only between <see cref="Arm"/> and
/// <see cref="Disarm"/> so it is inert during normal use.
/// </summary>
public sealed class CaptureCancelHook : IDisposable
{
    private readonly object _gate = new();
    private readonly NativeMethods.LowLevelKeyboardProc _proc;   // kept alive to avoid GC of the callback
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private volatile bool _armed;

    public CaptureCancelHook() => _proc = HookCallback;

    /// <summary>Raised on the hook thread when Esc is pressed while armed.</summary>
    public event EventHandler? EscPressed;

    public bool IsArmed => _armed;

    /// <summary>Install the hook (if needed) and start reacting to Esc.</summary>
    public void Arm()
    {
        lock (_gate)
        {
            _armed = true;
            if (_thread is not null)
            {
                return;
            }

            var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() =>
            {
                _threadId = NativeMethods.GetCurrentThreadId();
                _hook = NativeMethods.SetWindowsHookEx(
                    NativeMethods.WH_KEYBOARD_LL, _proc, NativeMethods.GetModuleHandle(null), 0);
                ready.Set();

                if (_hook == IntPtr.Zero)
                {
                    return;
                }

                while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    NativeMethods.TranslateMessage(ref msg);
                    NativeMethods.DispatchMessage(ref msg);
                }

                NativeMethods.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            })
            {
                IsBackground = true,
                Name = "JarvisLite-EscHook",
            };

            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait(2000);
        }
    }

    /// <summary>Stop reacting to Esc (the hook thread stays alive but inert until the next Arm).</summary>
    public void Disarm() => _armed = false;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == NativeMethods.HC_ACTION && _armed)
        {
            var message = (uint)wParam.ToInt32();
            if (message is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN)
            {
                var data = System.Runtime.InteropServices.Marshal
                    .PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                if (data.vkCode == NativeMethods.VK_ESCAPE)
                {
                    EscPressed?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        // Always forward — observe-only, never swallow the key.
        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _armed = false;
            var thread = _thread;
            if (thread is not null && _threadId != 0)
            {
                NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                thread.Join(1000);
            }

            _thread = null;
            _threadId = 0;
        }
    }
}
