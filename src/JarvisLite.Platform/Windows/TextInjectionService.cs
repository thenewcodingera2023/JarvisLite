using System.Windows;
using JarvisLite.Core.Abstractions;

namespace JarvisLite.Platform.Windows;

/// <summary>
/// Pastes text into a target window: save clipboard -> set text -> focus -> Ctrl+V ->
/// (optional) Enter -> restore clipboard. Clipboard work runs on a short-lived STA thread.
/// Enter is pressed only when <paramref name="pressEnter"/> is true (caller already applied policy).
/// </summary>
public sealed class TextInjectionService : ITextInjectionService
{
    private readonly IClaudeWindowService _windows;

    public TextInjectionService(IClaudeWindowService windows) => _windows = windows;

    public InjectionResult Inject(string text, long targetHandle, bool pressEnter)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new InjectionResult(false, "no text to inject");
        }

        string? savedText = null;
        var hadText = false;
        RunOnSta(() =>
        {
            if (Clipboard.ContainsText())
            {
                savedText = Clipboard.GetText();
                hadText = true;
            }
        });

        var didSet = false;
        RunOnSta(() =>
        {
            Clipboard.SetText(text);
            didSet = true;
        });

        if (!didSet)
        {
            return new InjectionResult(false, "could not write to the clipboard");
        }

        if (targetHandle != 0)
        {
            _windows.Focus(targetHandle);
            Thread.Sleep(90);

            // SAFETY: never paste/Enter unless the intended Claude window is actually in the foreground.
            // SetForegroundWindow can be refused by Windows; without this check the keystrokes would land
            // in whatever window the user currently has focused — an editor, a browser, or a shell that
            // would RUN the pasted text on Enter. Abort cleanly instead.
            if (NativeMethods.GetForegroundWindow().ToInt64() != targetHandle)
            {
                if (hadText && savedText is not null)
                {
                    RunOnSta(() => Clipboard.SetText(savedText));
                }

                return new InjectionResult(false, "aborted: the target Claude window is not in the foreground");
            }
        }
        else
        {
            Thread.Sleep(90);
        }

        SyntheticKeyboard.PasteCtrlV();

        if (pressEnter)
        {
            Thread.Sleep(130);
            SyntheticKeyboard.PressEnter();
        }

        // Restore the prior clipboard text after the paste has had time to land (non-text content can't be
        // round-tripped here). Skip the restore if the user copied something new in the meantime.
        if (hadText && savedText is not null)
        {
            var toRestore = savedText;
            var injected = text;
            _ = Task.Run(async () =>
            {
                await Task.Delay(1200).ConfigureAwait(false);
                RunOnSta(() =>
                {
                    if (Clipboard.ContainsText() && Clipboard.GetText() == injected)
                    {
                        Clipboard.SetText(toRestore);
                    }
                });
            });
        }

        return new InjectionResult(true, pressEnter ? "pasted and pressed Enter" : "pasted (no Enter)");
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
                // Clipboard access is best-effort; another app may hold the clipboard open.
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
