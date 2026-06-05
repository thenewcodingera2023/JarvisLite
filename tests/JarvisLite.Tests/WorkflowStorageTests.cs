using JarvisLite.Core.Workflow;
using Xunit;

namespace JarvisLite.Tests;

/// <summary>Storage + formatting + transform + template coverage for the workflow layer.</summary>
public class WorkflowStorageTests
{
    // A fixed clock so on-disk shapes are deterministic.
    private static readonly DateTimeOffset Clock = new(2026, 6, 5, 18, 42, 0, TimeSpan.FromHours(7));

    private static (LocalNotesStore store, string dir) NewStore()
    {
        var dir = Path.Combine(Path.GetTempPath(), "jarvislite-tests", Guid.NewGuid().ToString("N"));
        return (new LocalNotesStore(dir, () => Clock), dir);
    }

    // --- NoteFormatting matches the brief's examples ---

    [Fact]
    public void Capture_block_matches_brief_shape()
    {
        var block = NoteFormatting.Capture(Clock, "idea", "Claude Code - VietAlpha",
            "The pipeline should separate solver failures from annotation ambiguity.");

        Assert.Contains("## 2026-06-05 18:42", block);
        Assert.Contains("Type: idea", block);
        Assert.Contains("Context: Claude Code - VietAlpha", block);
        Assert.Contains("Text: The pipeline should separate solver failures from annotation ambiguity.", block);
    }

    [Fact]
    public void Reading_line_is_an_unchecked_task()
    {
        var line = NoteFormatting.Reading(Clock, "Kant Lectures on Ethics");
        Assert.Equal("- [ ] 2026-06-05 18:42 - Kant Lectures on Ethics", line);
    }

    [Fact]
    public void Realization_reconstructs_the_lead_in_once()
    {
        var a = NoteFormatting.Realization(Clock, "the bridge argument is the weak point");
        Assert.Contains("I just realized the bridge argument is the weak point", a);

        // Does not double up if the text already starts with the lead-in.
        var b = NoteFormatting.Realization(Clock, "I just realized X");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(b, "I just realized"));
    }

    // --- LocalNotesStore append behavior ---

    [Fact]
    public void AppendCapture_writes_markdown_and_journal_spine()
    {
        var (store, _) = NewStore();

        store.AppendCapture("separate solver failure from ambiguous annotation",
            windowTitle: "VS Code", project: "VietAlpha");

        Assert.True(File.Exists(store.CapturesPath));
        Assert.Contains("Type: idea", File.ReadAllText(store.CapturesPath));

        var journal = store.ReadJournal();
        Assert.Single(journal);
        Assert.Equal("idea", journal[0].Type);
        Assert.Equal("VietAlpha", journal[0].Project);
    }

    [Fact]
    public void Reading_and_realizations_are_stored_in_separate_files()
    {
        var (store, _) = NewStore();

        store.AppendReading("Kant Lectures on Ethics");
        store.AppendRealization("the bridge is the weak point");

        Assert.True(File.Exists(store.ReadingListPath));
        Assert.True(File.Exists(store.RealizationsPath));
        Assert.DoesNotContain("bridge", File.ReadAllText(store.ReadingListPath));
        Assert.Equal(1, store.ReadingListCount());
    }

    [Fact]
    public void Done_log_append_and_read_today()
    {
        var (store, _) = NewStore();
        store.AppendDone("microphone selection fix", project: "Jarvis");

        Assert.Contains("- [x] 2026-06-05 18:42 - microphone selection fix", File.ReadAllText(store.DoneLogPath));

        var today = DateOnly.FromDateTime(Clock.LocalDateTime);
        var done = store.ReadByType("done", today);
        Assert.Single(done);
        Assert.Equal("microphone selection fix", done[0].Text);
    }

    [Fact]
    public void ReadRecentCaptures_returns_newest_first_across_capture_kinds()
    {
        var (store, _) = NewStore();
        store.AppendCapture("idea one");
        store.AppendReading("a book");
        store.AppendRealization("an insight");

        var recent = store.ReadRecentCaptures(2);
        Assert.Equal(2, recent.Count);
        Assert.Equal("an insight", recent[0].Text); // newest first
    }

    // --- StateMemoryService ---

    [Fact]
    public void SetCurrentTask_persists_across_instances()
    {
        var path = Path.Combine(Path.GetTempPath(), "jarvislite-tests", Guid.NewGuid().ToString("N"), "state.json");
        new StateMemoryService(path, () => Clock).SetCurrentTask("recording overlay animation", "Jarvis");

        var reloaded = new StateMemoryService(path, () => Clock);
        Assert.NotNull(reloaded.CurrentTask);
        Assert.Equal("recording overlay animation", reloaded.CurrentTask!.Text);
        Assert.Equal("Jarvis", reloaded.CurrentTask.Project);
    }

    [Fact]
    public void LogDone_clears_current_only_when_it_matches()
    {
        var path = Path.Combine(Path.GetTempPath(), "jarvislite-tests", Guid.NewGuid().ToString("N"), "state.json");
        var state = new StateMemoryService(path, () => Clock);

        state.SetCurrentTask("implement overlay");
        state.LogDone("fixed an unrelated bug");
        Assert.NotNull(state.CurrentTask);               // unrelated done keeps the current task
        Assert.Equal("fixed an unrelated bug", state.LastTask!.Text);

        state.LogDone("implement overlay");
        Assert.Null(state.CurrentTask);                  // finishing the current task clears it
    }

    [Fact]
    public void Briefing_is_local_only_and_does_not_claim_calendar()
    {
        var stateObj = new WorkState { CurrentTask = new TaskSnapshot("write the docs", Clock) };
        var done = new[] { new JournalEntry(Clock, "done", "shipped parser") };

        var briefing = StateMemoryService.BuildBriefing(stateObj, done,
            Array.Empty<JournalEntry>(), Array.Empty<JournalEntry>(),
            DateOnly.FromDateTime(Clock.LocalDateTime));

        Assert.Contains("write the docs", briefing);
        Assert.Contains("shipped parser", briefing);
        Assert.Contains("local data only", briefing);
        Assert.DoesNotContain("calendar event", briefing);
    }

    // --- TextCleanup (local clipboard transform) ---

    [Fact]
    public void Cleanup_normalizes_whitespace_and_blank_lines()
    {
        var messy = "  hello   world  \r\n\r\n\r\n\r\n  next   line  ";
        var clean = TextCleanup.Clean(messy);

        Assert.Equal("hello world\n\n  next line", clean);
    }

    [Fact]
    public void Cleanup_dehyphenates_line_wraps_and_fixes_space_before_punct()
    {
        Assert.Equal("example", TextCleanup.Clean("exam-\nple"));
        Assert.Equal("done, really.", TextCleanup.Clean("done , really ."));
    }

    [Fact]
    public void Cleanup_empty_is_empty()
    {
        Assert.Equal("", TextCleanup.Clean(null));
        Assert.Equal("", TextCleanup.Clean("   \n\n  "));
    }

    // --- PromptTemplates ---

    [Fact]
    public void Thinking_templates_contain_scaffold_and_payload()
    {
        Assert.Contains("thinking partner", PromptTemplates.ThinkThrough("X problem"));
        Assert.Contains("X problem", PromptTemplates.ThinkThrough("X problem"));

        Assert.Contains("Do not be agreeable", PromptTemplates.PushBack("Y idea"));
        Assert.Contains("blind spots", PromptTemplates.BlindSpot("Z decision"));
        Assert.Contains("Z decision", PromptTemplates.BlindSpot("Z decision"));
    }

    [Fact]
    public void Clipboard_templates_embed_the_clipboard_text()
    {
        Assert.Contains("the long paragraph", PromptTemplates.Summarize("the long paragraph"));
        Assert.Contains("Vietnamese", PromptTemplates.Translate("Vietnamese", "hello"));
        Assert.Contains("hello", PromptTemplates.Translate("Vietnamese", "hello"));
        Assert.Contains("meaning", PromptTemplates.Rewrite("some text"), System.StringComparison.OrdinalIgnoreCase);
    }
}
