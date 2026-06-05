using System.Runtime.InteropServices;
using static JarvisLite.Platform.Windows.NativeMethods;

namespace JarvisLite.Platform.Windows;

/// <summary>Sends Ctrl+V and Enter via SendInput (more reliable than SendKeys for modifier combos).</summary>
internal static class SyntheticKeyboard
{
    private static INPUT Key(ushort vk, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = keyUp ? KEYEVENTF_KEYUP : 0,
                time = 0,
                dwExtraInfo = IntPtr.Zero,
            },
        },
    };

    private static void Send(params INPUT[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    public static void PasteCtrlV() => Send(
        Key(VK_CONTROL, keyUp: false),
        Key(VK_V, keyUp: false),
        Key(VK_V, keyUp: true),
        Key(VK_CONTROL, keyUp: true));

    public static void PressEnter() => Send(
        Key(VK_RETURN, keyUp: false),
        Key(VK_RETURN, keyUp: true));
}
