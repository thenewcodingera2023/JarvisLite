namespace JarvisLite.Core;

/// <summary>A project the user works in, loaded from the editable JSON registry.</summary>
public sealed class ProjectEntry
{
    /// <summary>Stable registry key (the JSON object key). Set during load.</summary>
    public string Key { get; set; } = "";

    public string DisplayName { get; set; } = "";

    /// <summary>Absolute folder opened when launching Claude Code for this project.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Spoken variants that should resolve to this project.</summary>
    public List<string> Aliases { get; set; } = new();

    /// <summary>The command run inside the project terminal. Only this (never dictated text) is executed.</summary>
    public string DefaultCommand { get; set; } = "claude";
}

/// <summary>A flat snapshot of a top-level OS window, produced by the platform window service.</summary>
public sealed record WindowInfo(
    long Handle,
    string Title,
    string ClassName,
    int ProcessId,
    string ProcessName,
    string? ProcessPath,
    bool IsVisible);

public enum ClaudeWindowKind
{
    Desktop,
    Code,
}

/// <summary>A <see cref="WindowInfo"/> the classifier recognised as a Claude surface.</summary>
public sealed record ClaudeWindow(
    WindowInfo Window,
    ClaudeWindowKind Kind,
    string? ProjectKey,
    string MatchReason);

/// <summary>Result of one speech capture. <see cref="TimedOut"/> distinguishes "heard nothing" from "heard something".</summary>
public sealed record Transcript(string Text, double Confidence, bool TimedOut = false)
{
    public static readonly Transcript Empty = new("", 0, true);

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);
}
