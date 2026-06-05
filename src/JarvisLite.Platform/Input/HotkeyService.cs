using JarvisLite.Core.Abstractions;
using JarvisLite.Platform.Windows;

namespace JarvisLite.Platform.Input;

/// <summary>
/// A single global push-to-talk hotkey. Registers with hWnd = NULL so WM_HOTKEY is posted to a
/// dedicated thread's message queue (no window needed, no admin). Default: Ctrl+Alt+Space.
/// </summary>
public sealed class HotkeyService : IHotkeyService
{
    private const int HotkeyId = 0xB001;

    private Thread? _thread;
    private uint _threadId;
    private volatile bool _registered;

    public event EventHandler? Triggered;

    public bool IsRegistered => _registered;

    public bool Register(string hotkey)
    {
        Unregister();

        if (!TryParse(hotkey, out var modifiers, out var vk))
        {
            return false;
        }

        var ready = new ManualResetEventSlim(false);

        _thread = new Thread(() =>
        {
            _threadId = NativeMethods.GetCurrentThreadId();
            _registered = NativeMethods.RegisterHotKey(
                IntPtr.Zero, HotkeyId, modifiers | NativeMethods.MOD_NOREPEAT, vk);
            ready.Set();

            if (!_registered)
            {
                return;
            }

            while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == NativeMethods.WM_HOTKEY && msg.wParam.ToInt32() == HotkeyId)
                {
                    Triggered?.Invoke(this, EventArgs.Empty);
                }
            }

            NativeMethods.UnregisterHotKey(IntPtr.Zero, HotkeyId);
        })
        {
            IsBackground = true,
            Name = "JarvisLite-Hotkey",
        };

        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(2000);

        return _registered;
    }

    public void Unregister()
    {
        var thread = _thread;
        if (thread is not null && _threadId != 0)
        {
            NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            thread.Join(1000);
        }

        _thread = null;
        _threadId = 0;
        _registered = false;
    }

    public void Dispose() => Unregister();

    /// <summary>Parse "Ctrl+Alt+Space" style specs into Win32 modifier flags + a virtual key code.</summary>
    public static bool TryParse(string spec, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        foreach (var rawToken in spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = rawToken.ToLowerInvariant();
            switch (token)
            {
                case "ctrl":
                case "control":
                    modifiers |= NativeMethods.MOD_CONTROL;
                    break;
                case "alt":
                    modifiers |= NativeMethods.MOD_ALT;
                    break;
                case "shift":
                    modifiers |= NativeMethods.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                case "meta":
                    modifiers |= NativeMethods.MOD_WIN;
                    break;
                default:
                    if (!TryParseKey(token, out vk))
                    {
                        return false;
                    }

                    break;
            }
        }

        return vk != 0;
    }

    private static bool TryParseKey(string token, out uint vk)
    {
        vk = 0;

        if (token.Length == 1)
        {
            var ch = char.ToUpperInvariant(token[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = ch;
                return true;
            }
        }

        switch (token)
        {
            case "space":
            case "spacebar":
                vk = 0x20;
                return true;
            case "enter":
            case "return":
                vk = 0x0D;
                return true;
            case "tab":
                vk = 0x09;
                return true;
            case "esc":
            case "escape":
                vk = 0x1B;
                return true;
            case "insert":
                vk = 0x2D;
                return true;
            case "delete":
            case "del":
                vk = 0x2E;
                return true;
        }

        if (token.Length is 2 or 3 && token[0] == 'f' && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + (fn - 1));
            return true;
        }

        return false;
    }
}
