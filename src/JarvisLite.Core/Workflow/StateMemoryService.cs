using System.Globalization;
using System.Text;
using System.Text.Json;

namespace JarvisLite.Core.Workflow;

/// <summary>
/// Persists the user's working state (current/last task, recent commands) to notes/state.json and
/// builds an honest local morning briefing. No Claude / calendar / email dependency — the briefing is
/// assembled strictly from on-disk local data, so it can never hallucinate appointments.
/// </summary>
public sealed class StateMemoryService
{
    private const int RecentCommandLimit = 20;

    private readonly string _path;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private WorkState _state;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public StateMemoryService(string statePath, Func<DateTimeOffset>? clock = null)
    {
        _path = statePath;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _state = Load();
    }

    public TaskSnapshot? CurrentTask
    {
        get { lock (_gate) { return _state.CurrentTask; } }
    }

    public TaskSnapshot? LastTask
    {
        get { lock (_gate) { return _state.LastTask; } }
    }

    public TaskSnapshot SetCurrentTask(string text, string? project = null)
    {
        lock (_gate)
        {
            var snapshot = new TaskSnapshot(text.Trim(), StartedAt: _clock(), Project: project);
            _state.CurrentTask = snapshot;
            Save();
            return snapshot;
        }
    }

    /// <summary>
    /// Record a finished item as the "last task". If it matches the current task, the current task is
    /// cleared (you finished what you were doing); otherwise the current task is left intact.
    /// </summary>
    public TaskSnapshot LogDone(string text, string? project = null)
    {
        lock (_gate)
        {
            var now = _clock();
            var finishedText = text.Trim();
            var current = _state.CurrentTask;
            var startedAt = MatchesCurrent(finishedText) ? current?.StartedAt : null;

            _state.LastTask = new TaskSnapshot(finishedText, StartedAt: startedAt, FinishedAt: now,
                Project: project ?? (MatchesCurrent(finishedText) ? current?.Project : null));

            if (MatchesCurrent(finishedText))
            {
                _state.CurrentTask = null;
            }

            Save();
            return _state.LastTask;
        }
    }

    public void RecordCommand(string summary)
    {
        lock (_gate)
        {
            _state.RecentCommands.Add($"{NoteFormatting.Stamp(_clock())} {summary}");
            while (_state.RecentCommands.Count > RecentCommandLimit)
            {
                _state.RecentCommands.RemoveAt(0);
            }

            Save();
        }
    }

    private bool MatchesCurrent(string finishedText) =>
        _state.CurrentTask is not null &&
        ProjectRegistry.Normalize(_state.CurrentTask.Text) == ProjectRegistry.Normalize(finishedText);

    private WorkState Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<WorkState>(json, JsonOptions) ?? new WorkState();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // Corrupt/locked state must not crash the app; start fresh.
        }

        return new WorkState();
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
        {
            System.IO.Directory.CreateDirectory(dir);
        }

        File.WriteAllText(_path, JsonSerializer.Serialize(_state, JsonOptions));
    }

    /// <summary>
    /// Build a "what was I working on?" one-liner from local state only.
    /// </summary>
    public string DescribeCurrent()
    {
        lock (_gate)
        {
            if (_state.CurrentTask is { } t)
            {
                var proj = string.IsNullOrWhiteSpace(t.Project) ? "" : $" ({t.Project})";
                var since = t.StartedAt is { } s ? $" — since {NoteFormatting.Stamp(s)}" : "";
                return $"Current task: {t.Text}{proj}{since}";
            }

            if (_state.LastTask is { } l)
            {
                return $"No current task. Last finished: {l.Text}.";
            }

            return "No current task set. Say \"start working on: …\".";
        }
    }

    /// <summary>
    /// Compose the morning briefing from local data only. The caller supplies journal slices so this
    /// method stays pure and testable; it never invents calendar/email content.
    /// </summary>
    public static string BuildBriefing(
        WorkState state,
        IReadOnlyList<JournalEntry> doneToday,
        IReadOnlyList<JournalEntry> recentReading,
        IReadOnlyList<JournalEntry> recentIdeas,
        DateOnly today)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Morning briefing — {today.ToString("yyyy-MM-dd (dddd)", CultureInfo.InvariantCulture)}");

        sb.AppendLine(state.CurrentTask is { } cur
            ? $"• Current task: {cur.Text}{Project(cur.Project)}"
            : "• Current task: (none set)");

        if (state.LastTask is { } last)
        {
            sb.AppendLine($"• Last finished: {last.Text}{Project(last.Project)}");
        }

        sb.AppendLine(doneToday.Count == 0
            ? "• Finished today: nothing logged yet"
            : $"• Finished today ({doneToday.Count}): " + string.Join("; ", doneToday.Select(d => d.Text)));

        if (recentIdeas.Count > 0)
        {
            sb.AppendLine($"• Open captures ({recentIdeas.Count}): " + string.Join("; ", recentIdeas.Select(i => Trunc(i.Text))));
        }

        if (recentReading.Count > 0)
        {
            sb.AppendLine($"• Reading list ({recentReading.Count}): " + string.Join("; ", recentReading.Select(r => Trunc(r.Text))));
        }

        sb.Append("(local data only — no calendar/email integration)");
        return sb.ToString();
    }

    private static string Project(string? p) => string.IsNullOrWhiteSpace(p) ? "" : $" [{p}]";

    private static string Trunc(string s) => s.Length <= 60 ? s : s[..57] + "…";
}
