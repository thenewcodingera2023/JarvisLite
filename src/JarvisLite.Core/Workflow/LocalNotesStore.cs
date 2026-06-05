namespace JarvisLite.Core.Workflow;

/// <summary>
/// Append-only local working memory. Every entry is written to a human-readable markdown view AND
/// mirrored as one line to <c>journal.jsonl</c> (the queryable spine that state-awareness / briefing
/// read). File I/O is intentionally simple and hand-inspectable; the clock is injectable for tests.
/// </summary>
public sealed class LocalNotesStore
{
    private readonly string _dir;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();

    public LocalNotesStore(string notesDir, Func<DateTimeOffset>? clock = null)
    {
        _dir = notesDir;
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    public string Directory => _dir;

    public string CapturesPath => Path.Combine(_dir, "captures.md");
    public string ReadingListPath => Path.Combine(_dir, "reading-list.md");
    public string RealizationsPath => Path.Combine(_dir, "realizations.md");
    public string DoneLogPath => Path.Combine(_dir, "done-log.md");
    public string DraftsPath => Path.Combine(_dir, "drafts.md");
    public string ThinkingLogPath => Path.Combine(_dir, "thinking-log.md");
    public string JournalPath => Path.Combine(_dir, "journal.jsonl");
    public string ClipboardHistoryPath => Path.Combine(_dir, "clipboard-history.jsonl");

    // --- Appends (each returns the journal entry it wrote, for UI feedback) ---

    public JournalEntry AppendCapture(string text, string? windowTitle = null, string? project = null)
    {
        var ts = _clock();
        var context = string.IsNullOrWhiteSpace(project) ? windowTitle : project;
        var entry = new JournalEntry(ts, CaptureKind.Idea.Token(), text, WindowTitle: windowTitle,
            Project: project, Tags: new[] { "idea" });
        AppendBlock(CapturesPath, NoteFormatting.Capture(ts, "idea", context, text));
        WriteJournal(entry);
        return entry;
    }

    public JournalEntry AppendReading(string text, string? windowTitle = null, string? project = null)
    {
        var ts = _clock();
        var entry = new JournalEntry(ts, CaptureKind.Reading.Token(), text, WindowTitle: windowTitle,
            Project: project, Tags: new[] { "reading" });
        AppendLine(ReadingListPath, NoteFormatting.Reading(ts, text));
        WriteJournal(entry);
        return entry;
    }

    public JournalEntry AppendRealization(string text, string? windowTitle = null, string? project = null)
    {
        var ts = _clock();
        var entry = new JournalEntry(ts, CaptureKind.Realization.Token(), text, WindowTitle: windowTitle,
            Project: project, Tags: new[] { "realization" });
        AppendBlock(RealizationsPath, NoteFormatting.Realization(ts, text));
        WriteJournal(entry);
        return entry;
    }

    public JournalEntry AppendDone(string text, string? project = null)
    {
        var ts = _clock();
        var entry = new JournalEntry(ts, CaptureKind.Done.Token(), text, Project: project, Tags: new[] { "done" });
        AppendLine(DoneLogPath, NoteFormatting.Done(ts, text, project));
        WriteJournal(entry);
        return entry;
    }

    public JournalEntry AppendDraft(string? recipient, string? topic, string content, string status = "draft")
    {
        var ts = _clock();
        var entry = new JournalEntry(ts, CaptureKind.Draft.Token(), content, Recipient: recipient,
            Mode: topic, Tags: new[] { "draft" });
        AppendBlock(DraftsPath, NoteFormatting.Draft(ts, recipient, topic, status, content));
        WriteJournal(entry);
        return entry;
    }

    public JournalEntry AppendThinking(string mode, string text)
    {
        var ts = _clock();
        var entry = new JournalEntry(ts, CaptureKind.Thinking.Token(), text, Mode: mode, Tags: new[] { "thinking" });
        AppendBlock(ThinkingLogPath, NoteFormatting.Thinking(ts, mode, text));
        WriteJournal(entry);
        return entry;
    }

    // --- Reads (from the journal spine) ---

    public IReadOnlyList<JournalEntry> ReadJournal()
    {
        lock (_gate)
        {
            if (!File.Exists(JournalPath))
            {
                return Array.Empty<JournalEntry>();
            }

            var result = new List<JournalEntry>();
            foreach (var line in File.ReadAllLines(JournalPath))
            {
                var parsed = NoteFormatting.ParseJournal(line);
                if (parsed is not null)
                {
                    result.Add(parsed);
                }
            }

            return result;
        }
    }

    /// <summary>Most recent capture-like entries (ideas / reading / realizations), newest first.</summary>
    public IReadOnlyList<JournalEntry> ReadRecentCaptures(int count)
    {
        var kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "idea", "reading", "realization" };
        return ReadJournal()
            .Where(e => kinds.Contains(e.Type))
            .Reverse()
            .Take(Math.Max(0, count))
            .ToList();
    }

    public IReadOnlyList<JournalEntry> ReadByType(string type, DateOnly? day = null)
    {
        return ReadJournal()
            .Where(e => string.Equals(e.Type, type, StringComparison.OrdinalIgnoreCase))
            .Where(e => day is null || DateOnly.FromDateTime(e.Timestamp.LocalDateTime) == day)
            .ToList();
    }

    public int ReadingListCount() => ReadByType("reading").Count;

    /// <summary>Save clipboard text that a local transform is about to overwrite, so it stays recoverable.</summary>
    public void AppendClipboardHistory(string previous)
    {
        if (string.IsNullOrEmpty(previous))
        {
            return;
        }

        lock (_gate)
        {
            EnsureDir();
            var line = NoteFormatting.Journal(new JournalEntry(_clock(), "clipboard", previous));
            File.AppendAllText(ClipboardHistoryPath, line + Environment.NewLine);
        }
    }

    // --- File helpers ---

    private void AppendBlock(string path, string block)
    {
        lock (_gate)
        {
            EnsureDir();
            var prefix = File.Exists(path) && new FileInfo(path).Length > 0 ? Environment.NewLine : "";
            File.AppendAllText(path, prefix + block);
        }
    }

    private void AppendLine(string path, string line)
    {
        lock (_gate)
        {
            EnsureDir();
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    private void WriteJournal(JournalEntry entry)
    {
        lock (_gate)
        {
            EnsureDir();
            File.AppendAllText(JournalPath, NoteFormatting.Journal(entry) + Environment.NewLine);
        }
    }

    private void EnsureDir() => System.IO.Directory.CreateDirectory(_dir);
}
