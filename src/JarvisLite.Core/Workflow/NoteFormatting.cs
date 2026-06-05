using System.Globalization;
using System.Text;
using System.Text.Json;

namespace JarvisLite.Core.Workflow;

/// <summary>
/// Pure markdown/JSONL formatters for the local note store. Kept separate from file I/O so the exact
/// on-disk shapes are unit-testable against the brief's examples. No OS calls.
/// </summary>
public static class NoteFormatting
{
    /// <summary>Human timestamp used in the markdown views, e.g. "2026-06-05 18:42".</summary>
    public static string Stamp(DateTimeOffset ts) =>
        ts.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>captures.md block (also reused for any "Type/Context/Text" capture).</summary>
    public static string Capture(DateTimeOffset ts, string type, string? context, string text) =>
        $"## {Stamp(ts)}{Environment.NewLine}" +
        $"Type: {type}{Environment.NewLine}" +
        $"Context: {Blank(context)}{Environment.NewLine}" +
        $"Text: {text.Trim()}{Environment.NewLine}";

    /// <summary>reading-list.md line: an unchecked task.</summary>
    public static string Reading(DateTimeOffset ts, string text) =>
        $"- [ ] {Stamp(ts)} - {text.Trim()}";

    /// <summary>realizations.md block. The lead-in is reconstructed so the file reads naturally.</summary>
    public static string Realization(DateTimeOffset ts, string text)
    {
        var body = text.Trim();
        if (!body.StartsWith("I just realized", StringComparison.OrdinalIgnoreCase))
        {
            body = "I just realized " + body;
        }

        return $"## {Stamp(ts)}{Environment.NewLine}{body}{Environment.NewLine}";
    }

    /// <summary>done-log.md line: a checked task, scannable per day.</summary>
    public static string Done(DateTimeOffset ts, string text, string? project)
    {
        var suffix = string.IsNullOrWhiteSpace(project) ? "" : $"  [{project!.Trim()}]";
        return $"- [x] {Stamp(ts)} - {text.Trim()}{suffix}";
    }

    /// <summary>drafts.md block: timestamp, recipient, topic, status, content.</summary>
    public static string Draft(DateTimeOffset ts, string? recipient, string? topic, string status, string content) =>
        $"## {Stamp(ts)}{Environment.NewLine}" +
        $"To: {Blank(recipient)}{Environment.NewLine}" +
        $"Topic: {Blank(topic)}{Environment.NewLine}" +
        $"Status: {status}{Environment.NewLine}" +
        $"{content.Trim()}{Environment.NewLine}";

    /// <summary>thinking-log.md block: the routed thinking prompt's input + mode.</summary>
    public static string Thinking(DateTimeOffset ts, string mode, string text) =>
        $"## {Stamp(ts)}{Environment.NewLine}" +
        $"Mode: {mode}{Environment.NewLine}" +
        $"{text.Trim()}{Environment.NewLine}";

    private static readonly JsonSerializerOptions JournalJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>One compact JSON line for journal.jsonl (no trailing newline).</summary>
    public static string Journal(JournalEntry entry) => JsonSerializer.Serialize(entry, JournalJson);

    public static JournalEntry? ParseJournal(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<JournalEntry>(line, JournalJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Blank(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value!.Trim();
}
