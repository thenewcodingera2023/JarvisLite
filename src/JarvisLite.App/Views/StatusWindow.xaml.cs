using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace JarvisLite.App.Views;

/// <summary>
/// The status/diagnostics panel. Closing hides it back to the tray (the app stays resident).
/// Applies the immersive dark title bar so the OS chrome matches the panel.
/// </summary>
public partial class StatusWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;

    public StatusWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            var enabled = 1;
            DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
        }
        catch
        {
            // Dark title bar is cosmetic; ignore if the attribute is unsupported.
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Keep the app alive in the tray; just hide the window.
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
