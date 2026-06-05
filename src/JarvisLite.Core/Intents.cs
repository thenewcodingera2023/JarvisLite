namespace JarvisLite.Core;

/// <summary>The fixed, deterministic set of things the voice controller can do.</summary>
public enum Intent
{
    Unknown = 0,
    OpenClaudeDesktop,
    OpenClaudeCodeProject,
    FocusClaudeProject,
    TypeIntoCurrentClaude,
    PasteIntoCurrentClaude,
    SendToCurrentClaude,
    ListClaudeWindows,
    ShowProjects,
    ShowMicrophones,
    RefreshMicrophones,
    UseMicrophone,

    // --- Workflow layer (local working-memory + Claude routing) ---

    // Capture (local, no window switch)
    CaptureIdea,
    AddReading,
    CaptureRealization,

    // Clipboard surgery
    ClipboardClean,        // local: normalize + replace clipboard
    ClipboardSummarize,    // Claude-routed
    ClipboardTranslate,    // Claude-routed (carries Language)
    ClipboardRewrite,      // Claude-routed (rewrite / improve / make concise)

    // Communication drafting
    DraftReply,            // Claude-routed (Text = topic)
    WriteMessage,          // local draft (Recipient + Text)
    ToneCheck,             // Claude-routed

    // Thinking partner (Claude-routed)
    ThinkThrough,
    PushBack,
    BlindSpot,
    Steelman,

    // State awareness (local)
    StateCurrent,
    StateStartTask,
    StateDone,
    StateDoneToday,
    MorningBriefing,
}

/// <summary>
/// The parsed result of a single utterance. Immutable; the parser is the only producer.
/// <see cref="Error"/> being non-null means "understood the shape but could not act" (e.g. unknown project).
/// </summary>
public sealed record Command
{
    public Intent Intent { get; init; } = Intent.Unknown;

    /// <summary>The raw transcript the parser received (after wake-phrase capture).</summary>
    public string Raw { get; init; } = "";

    /// <summary>Registry key of the resolved project, when the intent targets one.</summary>
    public string? ProjectKey { get; init; }

    /// <summary>Dictated text for the injection intents. Never executed as a shell command.</summary>
    public string? Text { get; init; }

    /// <summary>Target language for <see cref="Intent.ClipboardTranslate"/> (e.g. "vietnamese").</summary>
    public string? Language { get; init; }

    /// <summary>Recipient/person for <see cref="Intent.WriteMessage"/>.</summary>
    public string? Recipient { get; init; }

    /// <summary>True only for an explicit "send ..." intent — the one case Enter may be pressed.</summary>
    public bool Send { get; init; }

    /// <summary>Human-readable explanation of why this parse was chosen (for logs/diagnostics).</summary>
    public string MatchReason { get; init; } = "";

    /// <summary>Non-null when the command was understood but cannot be executed safely.</summary>
    public string? Error { get; init; }

    /// <summary>Speech confidence 0..1 (1.0 for typed/test input).</summary>
    public double Confidence { get; init; } = 1.0;

    public bool IsInjection =>
        Intent is Intent.TypeIntoCurrentClaude or Intent.PasteIntoCurrentClaude or Intent.SendToCurrentClaude;

    public bool HasError => !string.IsNullOrEmpty(Error);
}
