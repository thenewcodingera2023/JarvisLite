using System.Windows;
using JarvisLite.Core.Abstractions;

namespace JarvisLite.Platform.Windows;

/// <summary>
/// Text-only clipboard access via a short-lived STA thread (WPF <see cref="Clipboard"/> requires STA
/// and a held clipboard can throw transiently). Mirrors the access pattern in
/// <see cref="TextInjectionService"/>. Non-text or inaccessible clipboard reads return null.
/// </summary>
public sealed class WindowsClipboardService : IClipboardService
{
    public string? GetText()
    {
        string? text = null;
        RunOnSta(() =>
        {
            if (Clipboard.ContainsText())
            {
                text = Clipboard.GetText();
            }
        });

        return text;
    }

    public bool SetText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var ok = false;
        RunOnSta(() =>
        {
            Clipboard.SetText(text);
            ok = true;
        });

        return ok;
    }

    private static void RunOnSta(Action action)
    {
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch
            {
                // Another app may hold the clipboard open; treat as a transient miss.
            }
        })
        {
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(2));
    }
}
