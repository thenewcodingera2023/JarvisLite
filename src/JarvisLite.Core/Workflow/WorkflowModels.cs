namespace JarvisLite.Core.Workflow;

/// <summary>The kind of thing captured into local working memory. The string form is the journal "type".</summary>
public enum CaptureKind
{
    Idea,
    Reading,
    Realization,
    Done,
    Draft,
    Thinking,
}

public static class CaptureKindExtensions
{
    /// <summary>Stable lowercase token used in journal.jsonl and the markdown "Type:" line.</summary>
    public static string Token(this CaptureKind kind) => kind switch
    {
        CaptureKind.Idea => "idea",
        CaptureKind.Reading => "reading",
        CaptureKind.Realization => "realization",
        CaptureKind.Done => "done",
        CaptureKind.Draft => "draft",
        CaptureKind.Thinking => "thinking",
        _ => "idea",
    };
}

/// <summary>
/// One line of the queryable spine (notes/journal.jsonl). Every capture/state mutation mirrors here so
/// state-awareness and the briefing read structured data, not re-parsed markdown.
/// </summary>
public sealed record JournalEntry(
    DateTimeOffset Timestamp,
    string Type,
    string Text,
    string Source = "voice",
    string? WindowTitle = null,
    string? Project = null,
    IReadOnlyList<string>? Tags = null,
    string? Recipient = null,
    string? Mode = null);

/// <summary>A point-in-time task record stored in state.json.</summary>
public sealed record TaskSnapshot(
    string Text,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null,
    string? Project = null);

/// <summary>Persistent working-memory state (notes/state.json). Mutable for camelCase JSON round-tripping.</summary>
public sealed class WorkState
{
    public TaskSnapshot? CurrentTask { get; set; }

    public TaskSnapshot? LastTask { get; set; }

    public List<string> RecentCommands { get; set; } = new();
}
