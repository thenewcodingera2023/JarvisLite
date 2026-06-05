namespace JarvisLite.Core;

/// <summary>The decision of whether (and how) to inject text. Plain data, easy to log and test.</summary>
public sealed record InjectionDecision(bool Proceed, bool PressEnter, string Reason)
{
    public static InjectionDecision No(string reason) => new(false, false, reason);
}

/// <summary>
/// The single safety gate for putting text into a Claude window. Centralised and pure so the
/// "never auto-send unless explicitly asked" rule is provable in tests:
///  - refuse empty / whitespace text,
///  - refuse low-confidence transcripts,
///  - press Enter ONLY for an explicit "send ..." intent AND only when auto-send is enabled.
/// </summary>
public static class InjectionPolicy
{
    public static InjectionDecision Decide(Command command, AppSettings settings) =>
        Decide(command.Intent, command.Text, command.Confidence, settings);

    public static InjectionDecision Decide(Intent intent, string? text, double confidence, AppSettings settings)
    {
        if (intent is not (Intent.TypeIntoCurrentClaude or Intent.PasteIntoCurrentClaude or Intent.SendToCurrentClaude))
        {
            return InjectionDecision.No("not a text-injection intent");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return InjectionDecision.No("refused: empty or whitespace transcript");
        }

        if (confidence < settings.ConfidenceThreshold)
        {
            return InjectionDecision.No(
                $"refused: confidence {confidence:0.00} below threshold {settings.ConfidenceThreshold:0.00}");
        }

        if (intent == Intent.SendToCurrentClaude)
        {
            return settings.AutoSendEnabled
                ? new InjectionDecision(true, true, "send intent + auto-send enabled -> paste then Enter")
                : new InjectionDecision(true, false, "send intent but auto-send disabled -> paste only (no Enter)");
        }

        return new InjectionDecision(true, false, $"{intent} -> paste only (no Enter)");
    }
}
