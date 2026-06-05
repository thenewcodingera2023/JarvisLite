using System;
using System.Linq;
using JarvisLite.App.Logging;
using JarvisLite.Core;
using JarvisLite.Core.Abstractions;
using JarvisLite.Core.Workflow;

namespace JarvisLite.App.Workflow;

/// <summary>The result of handling a workflow command. <see cref="Routed"/> flips the HUD to its
/// "→ Claude" flavor; local actions show "saved".</summary>
public sealed record WorkflowOutcome(bool Ok, string Message, bool Routed = false)
{
    public static WorkflowOutcome Local(string message) => new(true, message, Routed: false);
    public static WorkflowOutcome RoutedOk(string message) => new(true, message, Routed: true);
    public static WorkflowOutcome Fail(string message) => new(false, message, Routed: false);
}

/// <summary>Context captured at command time (the window the user was in before any Claude focus).</summary>
public sealed record WorkflowContext(string? WindowTitle, string? Project, string RawText);

/// <summary>
/// Executes the workflow-layer intents. Local actions (capture / clipboard cleanup / state) write to
/// the local store and never switch windows; LLM-style actions build a structured prompt and route it
/// into Claude via the injected delegate (paste only — never Enter). Honest by construction: it only
/// reports "replaced"/"saved" when it actually did, and "routed" when it pasted a prompt.
/// </summary>
public sealed class WorkflowCommandRouter
{
    private readonly LocalNotesStore _notes;
    private readonly StateMemoryService _state;
    private readonly IClipboardService _clipboard;
    private readonly AppSettings _settings;
    private readonly AppLogger _log;
    private readonly Func<string, (bool ok, string message)> _routeToClaude;
    private readonly Action _requestPanel;

    public WorkflowCommandRouter(
        LocalNotesStore notes,
        StateMemoryService state,
        IClipboardService clipboard,
        AppSettings settings,
        AppLogger log,
        Func<string, (bool ok, string message)> routeToClaude,
        Action requestPanel)
    {
        _notes = notes;
        _state = state;
        _clipboard = clipboard;
        _settings = settings;
        _log = log;
        _routeToClaude = routeToClaude;
        _requestPanel = requestPanel;
    }

    public static bool Handles(Intent intent) => intent is
        Intent.CaptureIdea or Intent.AddReading or Intent.CaptureRealization or
        Intent.ClipboardClean or Intent.ClipboardSummarize or Intent.ClipboardTranslate or Intent.ClipboardRewrite or
        Intent.DraftReply or Intent.WriteMessage or Intent.ToneCheck or
        Intent.ThinkThrough or Intent.PushBack or Intent.BlindSpot or Intent.Steelman or
        Intent.StateCurrent or Intent.StateStartTask or Intent.StateDone or Intent.StateDoneToday or Intent.MorningBriefing;

    public WorkflowOutcome Handle(Command command, WorkflowContext ctx)
    {
        var text = command.Text ?? "";
        return command.Intent switch
        {
            // --- Capture (local) ---
            Intent.CaptureIdea => Capture(() => _notes.AppendCapture(text, ctx.WindowTitle, ctx.Project), "Captured idea."),
            Intent.AddReading => Capture(() => _notes.AppendReading(text, ctx.WindowTitle, ctx.Project), "Added to reading list."),
            Intent.CaptureRealization => Capture(() => _notes.AppendRealization(text, ctx.WindowTitle, ctx.Project), "Saved realization."),

            // --- Clipboard surgery ---
            Intent.ClipboardClean => CleanClipboard(),
            Intent.ClipboardSummarize => RouteClipboard(PromptTemplates.Summarize, "summarize"),
            Intent.ClipboardTranslate => RouteClipboard(clip => PromptTemplates.Translate(command.Language ?? "English", clip), $"translate → {command.Language}"),
            Intent.ClipboardRewrite => RouteClipboard(PromptTemplates.Rewrite, "rewrite"),

            // --- Communication drafting ---
            Intent.DraftReply => DraftReply(text),
            Intent.WriteMessage => WriteMessage(command.Recipient, text),
            Intent.ToneCheck => Route(PromptTemplates.ToneCheck(text), "tone check"),

            // --- Thinking partner ---
            Intent.ThinkThrough => Think("think_through", PromptTemplates.ThinkThrough(text), text),
            Intent.PushBack => Think("push_back", PromptTemplates.PushBack(text), text),
            Intent.BlindSpot => Think("blind_spot", PromptTemplates.BlindSpot(text), text),
            Intent.Steelman => Think("steelman", PromptTemplates.Steelman(text), text),

            // --- State awareness (local) ---
            Intent.StateCurrent => Info(_state.DescribeCurrent()),
            Intent.StateStartTask => StartTask(text, ctx.Project),
            Intent.StateDone => LogDone(text, ctx.Project),
            Intent.StateDoneToday => DoneToday(),
            Intent.MorningBriefing => Briefing(),

            _ => WorkflowOutcome.Fail("Unsupported workflow command."),
        };
    }

    // --- Capture ---

    private WorkflowOutcome Capture(Action append, string ok)
    {
        append();
        _log.Info("capture", ok);
        return WorkflowOutcome.Local(ok);
    }

    // --- Clipboard ---

    private WorkflowOutcome CleanClipboard()
    {
        var current = _clipboard.GetText();
        if (string.IsNullOrEmpty(current))
        {
            return WorkflowOutcome.Fail("Clipboard is empty or not text.");
        }

        var cleaned = TextCleanup.Clean(current);
        if (cleaned.Length == 0)
        {
            return WorkflowOutcome.Fail("Nothing to clean in the clipboard.");
        }

        if (_settings.Workflow.ClipboardHistoryEnabled)
        {
            _notes.AppendClipboardHistory(current);
        }

        if (!_clipboard.SetText(cleaned))
        {
            return WorkflowOutcome.Fail("Could not write the cleaned text to the clipboard.");
        }

        _log.Info("clipboard", $"Cleaned clipboard ({current.Length} -> {cleaned.Length} chars).");
        return WorkflowOutcome.Local($"Clipboard cleaned ({current.Length}→{cleaned.Length} chars).");
    }

    private WorkflowOutcome RouteClipboard(Func<string, string> buildPrompt, string label)
    {
        var current = _clipboard.GetText();
        if (string.IsNullOrEmpty(current))
        {
            return WorkflowOutcome.Fail("Clipboard is empty or not text.");
        }

        return Route(buildPrompt(current), $"clipboard {label}");
    }

    // --- Drafting ---

    private WorkflowOutcome DraftReply(string topic)
    {
        var clip = _clipboard.GetText();
        var emailContext = LooksLikeEmail(clip) ? clip : null;
        var prompt = PromptTemplates.DraftReply(topic, emailContext);
        var (ok, message) = _routeToClaude(prompt);
        _notes.AppendDraft(recipient: null, topic: topic,
            content: emailContext is null ? "(routed to Claude — paste the email to reply to)" : "(routed to Claude with clipboard email)",
            status: ok ? "routed" : "route-failed");
        return ok ? WorkflowOutcome.RoutedOk($"Reply draft routed to Claude ({(emailContext is null ? "no email in clipboard" : "used clipboard email")}).") : WorkflowOutcome.Fail(message);
    }

    private WorkflowOutcome WriteMessage(string? recipient, string content)
    {
        // Local: save the draft and copy it so it can be pasted into any messaging app. Never sends.
        _notes.AppendDraft(recipient, topic: null, content: content, status: "draft");
        var copied = _clipboard.SetText(content);
        _log.Info("draft", $"Saved message draft to {recipient ?? "(unspecified)"}.");
        var to = string.IsNullOrWhiteSpace(recipient) ? "" : $" to {recipient}";
        return WorkflowOutcome.Local($"Draft{to} saved{(copied ? " & copied to clipboard" : "")}.");
    }

    // --- Thinking ---

    private WorkflowOutcome Think(string mode, string prompt, string input)
    {
        _notes.AppendThinking(mode, input);
        return Route(prompt, $"thinking:{mode}");
    }

    // --- State ---

    private WorkflowOutcome StartTask(string text, string? project)
    {
        _state.SetCurrentTask(text, project);
        _log.Info("state", $"Current task set: {text}");
        return WorkflowOutcome.Local($"Now working on: {text}.");
    }

    private WorkflowOutcome LogDone(string text, string? project)
    {
        _notes.AppendDone(text, project);
        _state.LogDone(text, project);
        _log.Info("state", $"Logged done: {text}");
        return WorkflowOutcome.Local($"Logged as done: {text}.");
    }

    private WorkflowOutcome DoneToday()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var done = _notes.ReadByType("done", today);
        _requestPanel();
        if (done.Count == 0)
        {
            return WorkflowOutcome.Local("Nothing logged as done today yet.");
        }

        var summary = string.Join("; ", done.Select(d => d.Text));
        _log.Info("state", $"Done today ({done.Count}): {summary}");
        return WorkflowOutcome.Local($"Finished today ({done.Count}): {summary}");
    }

    private WorkflowOutcome Briefing()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var state = new WorkState { CurrentTask = _state.CurrentTask, LastTask = _state.LastTask };
        var briefing = StateMemoryService.BuildBriefing(
            state,
            _notes.ReadByType("done", today),
            _notes.ReadByType("reading").TakeLast(5).ToList(),
            _notes.ReadByType("idea").TakeLast(5).ToList(),
            today);

        _log.Info("briefing", briefing.Replace(Environment.NewLine, " | "));
        _requestPanel();
        return WorkflowOutcome.Local(briefing);
    }

    private WorkflowOutcome Info(string message)
    {
        _requestPanel();
        return WorkflowOutcome.Local(message);
    }

    // --- Claude routing ---

    private WorkflowOutcome Route(string prompt, string label)
    {
        var (ok, message) = _routeToClaude(prompt);
        _log.Info("route", $"{label}: {message}");
        return ok ? WorkflowOutcome.RoutedOk(message) : WorkflowOutcome.Fail(message);
    }

    private static bool LooksLikeEmail(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (text!.Contains('@') || text.Contains("From:", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Subject:", StringComparison.OrdinalIgnoreCase) || text.Length > 80);
}
