using System.Text.RegularExpressions;

namespace JarvisLite.Core;

/// <summary>
/// Deterministic, transparent transcript -> <see cref="Command"/> parser. No LLM.
/// Dictation (text-bearing) intents are matched first; their lead-in phrases accept an
/// optional colon, because speech-to-text rarely emits punctuation ("paste this into claude X"
/// and "paste this into claude: X" both work). Unknown input is a safe no-op (Intent.Unknown).
/// </summary>
public sealed class CommandParser
{
    private readonly ProjectRegistry _registry;
    private readonly string _wakePhrase;

    public CommandParser(ProjectRegistry registry, string wakePhrase = "hey claude")
    {
        _registry = registry;
        _wakePhrase = ProjectRegistry.Normalize(wakePhrase);
    }

    // Most-specific lead-ins first. \b after the lead-in prevents mid-word splits ("into" != "in").
    // The generic lead-ins carry a negative lookahead so a bare "send this to claude" (no payload)
    // does NOT fall through and capture the stray words "to claude" as text (which would auto-send).
    private static readonly (Regex Rx, Intent Intent, bool Send)[] Dictation =
    {
        (Lead(@"send this to (the )?current claude window"), Intent.SendToCurrentClaude, true),
        (Lead(@"send this to claude"), Intent.SendToCurrentClaude, true),
        (Lead(@"send this", @"(?! to (the )?(current )?claude\b)"), Intent.SendToCurrentClaude, true),
        (Lead(@"paste this into (the )?current claude window"), Intent.PasteIntoCurrentClaude, false),
        (Lead(@"paste this into claude"), Intent.PasteIntoCurrentClaude, false),
        (Lead(@"paste this", @"(?! into (the )?(current )?claude\b)"), Intent.PasteIntoCurrentClaude, false),
        (Lead(@"type this into claude"), Intent.TypeIntoCurrentClaude, false),
        (Lead(@"type this in"), Intent.TypeIntoCurrentClaude, false),
        (Lead(@"type this", @"(?! into claude\b)(?! in\b)"), Intent.TypeIntoCurrentClaude, false),
    };

    // <guard> (optional negative lookahead) sits between the lead-in and the word boundary so a generic
    // lead-in won't swallow a more specific lead-in's continuation when there is no payload.
    private static Regex Lead(string lead, string guard = "") => new(
        @"^\s*" + lead + guard + @"\b\s*[:,–\-]?\s*(?<text>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

    // Workflow lead-ins (carry free text). Disjoint from the injection lead-ins above, so order between
    // the two tables does not matter. Empty payload -> Unknown (same rule as the injection lead-ins).
    private static readonly (Regex Rx, Intent Intent)[] WorkflowLeadIns =
    {
        // Capture
        (Lead(@"capture this"), Intent.CaptureIdea),
        (Lead(@"log idea"), Intent.CaptureIdea),
        (Lead(@"note this"), Intent.CaptureIdea),
        (Lead(@"add to my reading list"), Intent.AddReading),
        (Lead(@"add to reading list"), Intent.AddReading),
        (Lead(@"i just realized"), Intent.CaptureRealization),
        (Lead(@"i just realised"), Intent.CaptureRealization),
        // Thinking partner
        (Lead(@"think through this with me"), Intent.ThinkThrough),
        (Lead(@"think through this"), Intent.ThinkThrough),
        (Lead(@"push back on this"), Intent.PushBack),
        (Lead(@"challenge this"), Intent.PushBack),
        (Lead(@"what am i missing about"), Intent.BlindSpot),
        (Lead(@"steelman this"), Intent.Steelman),
        (Lead(@"steel man this"), Intent.Steelman),
        // Tone / drafting
        (Lead(@"is my tone okay"), Intent.ToneCheck),
        (Lead(@"is my tone ok"), Intent.ToneCheck),
        (Lead(@"check my tone"), Intent.ToneCheck),
        (Lead(@"draft this more politely"), Intent.ToneCheck),
        (Lead(@"make this message clearer"), Intent.ToneCheck),
        (Lead(@"make this clearer"), Intent.ToneCheck),
        (Lead(@"draft a reply to my last email about"), Intent.DraftReply),
        (Lead(@"draft a reply about"), Intent.DraftReply),
        (Lead(@"draft a reply to"), Intent.DraftReply),
        // State
        (Lead(@"start working on"), Intent.StateStartTask),
        (Lead(@"set current task"), Intent.StateStartTask),
        (Lead(@"set my current task"), Intent.StateStartTask),
        (Lead(@"log what i just finished"), Intent.StateDone),
        (Lead(@"log what i finished"), Intent.StateDone),
        (Lead(@"log that i finished"), Intent.StateDone),
    };

    private static readonly Regex TranslateClipboard = new(
        @"^translate (?:my |the )?clipboard (?:in)?to (?<lang>.+?)[\s.?!]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // person up to the first ":" / "," / " saying " separator; the rest is the message content.
    private static readonly Regex WriteMessageRx = new(
        @"^write (?:a )?(?:message|note|text) to (?<person>.+?)\s*(?::|,|\s+saying\s+)\s*(?<content>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>Languages the local translate command accepts; anything else surfaces a clear error.</summary>
    private static readonly Dictionary<string, string> KnownLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["english"] = "English",
        ["vietnamese"] = "Vietnamese",
    };

    private static readonly Regex OpenProject = new(
        @"^(open|launch|start)\s+claude(\s+code)?\s+(in|for)\s+(?<proj>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SwitchProject = new(
        @"^(switch to|switch|focus|go to|activate|jump to)\s+(claude(\s+code)?\s+(in|for|to)\s+)?(?<proj>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UseMicrophone = new(
        @"^(?:" +
        @"(?:use|select)\s+(?:the\s+)?(?<mic>.+?)\s+(?:microphone|mic)" +
        @"|(?:use|select)\s+(?:the\s+)?(?:microphone|mic)\s+(?<mic>.+?)" +
        @"|(?:switch|change|set)\s+(?:the\s+)?(?:microphone|mic)\s+to\s+(?<mic>.+?)" +
        @")$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Command Parse(string transcript, double confidence = 1.0)
    {
        var raw = transcript ?? "";
        var working = StripWake(raw).Trim();

        if (working.Length == 0)
        {
            return new Command { Intent = Intent.Unknown, Raw = raw, Confidence = confidence, MatchReason = "empty utterance" };
        }

        // 1) Dictation intents (carry free text).
        foreach (var (rx, intent, send) in Dictation)
        {
            var match = rx.Match(working);
            if (!match.Success)
            {
                continue;
            }

            var text = match.Groups["text"].Value.Trim().TrimEnd('.', ' ', ',');
            if (text.Length == 0)
            {
                return new Command
                {
                    Intent = Intent.Unknown,
                    Raw = raw,
                    Confidence = confidence,
                    MatchReason = "dictation lead-in with no text",
                };
            }

            return new Command
            {
                Intent = intent,
                Raw = raw,
                Text = text,
                Send = send,
                Confidence = confidence,
                MatchReason = $"dictation lead-in -> {intent}",
            };
        }

        var norm = ProjectRegistry.Normalize(working);

        // 1.5) Workflow layer (capture / clipboard / thinking / drafting / state). Checked before the
        // greedy project rules so "what was I working on" / "start working on …" are never eaten.
        var workflow = TryWorkflow(working, norm, raw, confidence);
        if (workflow is not null)
        {
            return workflow;
        }

        // 2) Structured, project-free intents.
        if (norm is "open claude desktop" or "open desktop" or "open claude")
        {
            return Structured(Intent.OpenClaudeDesktop, raw, confidence, "open claude desktop");
        }

        if (norm is "list claude windows" or "show claude windows" or "list windows"
            or "show windows" or "list claude" or "what claude windows")
        {
            return Structured(Intent.ListClaudeWindows, raw, confidence, "list claude windows");
        }

        if (norm is "show projects" or "list projects" or "show my projects"
            or "what projects" or "what projects do i have")
        {
            return Structured(Intent.ShowProjects, raw, confidence, "show projects");
        }

        // 3) Microphone control (checked before the greedy "switch to X" project rule).
        if (norm is "show microphones" or "list microphones" or "show mics" or "list mics"
            or "show microphone" or "list microphone" or "what microphones" or "show input devices")
        {
            return Structured(Intent.ShowMicrophones, raw, confidence, "show microphones");
        }

        if (norm is "refresh microphone" or "refresh microphones" or "reload microphones"
            or "reload microphone" or "rescan microphones" or "refresh mics" or "refresh devices")
        {
            return Structured(Intent.RefreshMicrophones, raw, confidence, "refresh microphones");
        }

        var useMic = UseMicrophone.Match(working);
        if (useMic.Success)
        {
            var mic = useMic.Groups["mic"].Value.Trim();
            return new Command
            {
                Intent = Intent.UseMicrophone,
                Raw = raw,
                Text = mic,
                Confidence = confidence,
                MatchReason = $"use microphone -> \"{mic}\"",
            };
        }

        // 4) Project-targeted intents.
        var open = OpenProject.Match(working);
        if (open.Success)
        {
            return ResolveProject(Intent.OpenClaudeCodeProject, open.Groups["proj"].Value, raw, confidence);
        }

        var sw = SwitchProject.Match(working);
        if (sw.Success)
        {
            var projPhrase = sw.Groups["proj"].Value;
            // "switch to claude desktop" should focus/open the desktop, not look up a project.
            if (ProjectRegistry.Normalize(projPhrase) is "claude desktop" or "desktop")
            {
                return Structured(Intent.OpenClaudeDesktop, raw, confidence, "switch to claude desktop");
            }

            return ResolveProject(Intent.FocusClaudeProject, projPhrase, raw, confidence);
        }

        return new Command { Intent = Intent.Unknown, Raw = raw, Confidence = confidence, MatchReason = "no rule matched" };
    }

    /// <summary>
    /// Parse the workflow-layer commands. Returns null if none match (the caller falls through to the
    /// project rules). Payload lead-ins with an empty payload return <see cref="Intent.Unknown"/>, the
    /// same safe no-op the injection lead-ins use.
    /// </summary>
    private Command? TryWorkflow(string working, string norm, string raw, double confidence)
    {
        // a) Payload-bearing lead-ins (free text after the phrase).
        foreach (var (rx, intent) in WorkflowLeadIns)
        {
            var match = rx.Match(working);
            if (!match.Success)
            {
                continue;
            }

            // Strip any leftover separator the regex let `.+` swallow (e.g. "capture this:" -> ":").
            var text = match.Groups["text"].Value.Trim().TrimStart(':', ',', '–', '-').Trim().TrimEnd('.', ' ', ',');
            if (text.Length == 0)
            {
                return new Command
                {
                    Intent = Intent.Unknown,
                    Raw = raw,
                    Confidence = confidence,
                    MatchReason = "workflow lead-in with no text",
                };
            }

            return new Command
            {
                Intent = intent,
                Raw = raw,
                Text = text,
                Confidence = confidence,
                MatchReason = $"workflow lead-in -> {intent}",
            };
        }

        // b) "write a message to <person>: <content>".
        var write = WriteMessageRx.Match(working);
        if (write.Success)
        {
            var person = write.Groups["person"].Value.Trim().TrimEnd('.', ',', ' ');
            var content = write.Groups["content"].Value.Trim().TrimEnd(' ');
            if (person.Length == 0 || content.Length == 0)
            {
                return new Command { Intent = Intent.Unknown, Raw = raw, Confidence = confidence, MatchReason = "write message missing person or content" };
            }

            return new Command
            {
                Intent = Intent.WriteMessage,
                Raw = raw,
                Recipient = person,
                Text = content,
                Confidence = confidence,
                MatchReason = $"write message -> {person}",
            };
        }

        // c) "translate my clipboard to <language>".
        var translate = TranslateClipboard.Match(working);
        if (translate.Success)
        {
            var langPhrase = translate.Groups["lang"].Value.Trim();
            if (!KnownLanguages.TryGetValue(ProjectRegistry.Normalize(langPhrase), out var language))
            {
                return new Command
                {
                    Intent = Intent.ClipboardTranslate,
                    Raw = raw,
                    Confidence = confidence,
                    Error = $"Unknown language \"{langPhrase}\". Supported: {string.Join(", ", KnownLanguages.Values)}.",
                    MatchReason = "clipboard translate -> unknown language",
                };
            }

            return new Command
            {
                Intent = Intent.ClipboardTranslate,
                Raw = raw,
                Language = language,
                Confidence = confidence,
                MatchReason = $"clipboard translate -> {language}",
            };
        }

        // d) No-payload structured workflow phrases (operate on clipboard / local state).
        var intentForNorm = norm switch
        {
            "clean up my clipboard" or "cleanup my clipboard" or "clean my clipboard" or "tidy my clipboard"
                => Intent.ClipboardClean,
            "summarize my clipboard" or "summarise my clipboard" or "summarize the clipboard" or "summarise the clipboard"
                => Intent.ClipboardSummarize,
            "rewrite my clipboard" or "rewrite the clipboard" or "improve my clipboard"
                or "make my clipboard concise" or "make my clipboard shorter" or "polish my clipboard"
                => Intent.ClipboardRewrite,
            "what was i working on" or "what was i doing" or "what am i working on" or "what was i working on before"
                => Intent.StateCurrent,
            "what did i finish today" or "what did i do today" or "what have i finished today" or "what did i complete today"
                => Intent.StateDoneToday,
            "morning briefing" or "morning brief" or "daily briefing" or "brief me" or "give me my morning briefing"
                => Intent.MorningBriefing,
            _ => Intent.Unknown,
        };

        return intentForNorm == Intent.Unknown
            ? null
            : Structured(intentForNorm, raw, confidence, $"workflow -> {intentForNorm}");
    }

    private Command ResolveProject(Intent intent, string projectPhrase, string raw, double confidence)
    {
        var match = _registry.Resolve(projectPhrase);
        if (match is null)
        {
            var known = _registry.Projects.Count == 0
                ? "(none configured)"
                : string.Join(", ", _registry.Projects.Select(p => p.DisplayName));

            return new Command
            {
                Intent = intent,
                Raw = raw,
                Confidence = confidence,
                Error = $"No project matches \"{projectPhrase.Trim()}\". Known projects: {known}.",
                MatchReason = "project not found",
            };
        }

        return new Command
        {
            Intent = intent,
            Raw = raw,
            Confidence = confidence,
            ProjectKey = match.Project.Key,
            MatchReason = $"{intent} -> {match.Project.DisplayName} ({match.Reason})",
        };
    }

    private static Command Structured(Intent intent, string raw, double confidence, string reason) =>
        new() { Intent = intent, Raw = raw, Confidence = confidence, MatchReason = reason };

    /// <summary>Remove a leading wake phrase (and a trailing comma) while preserving original casing of the rest.</summary>
    private string StripWake(string s)
    {
        if (_wakePhrase.Length == 0)
        {
            return s;
        }

        var norm = ProjectRegistry.Normalize(s);
        if (norm == _wakePhrase)
        {
            return "";
        }

        if (norm.StartsWith(_wakePhrase + " ", StringComparison.Ordinal))
        {
            var wakeWordCount = _wakePhrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            return StripLeadingWords(s, wakeWordCount);
        }

        return s;
    }

    private static string StripLeadingWords(string s, int wordCount)
    {
        var trimmed = s.TrimStart();
        var i = 0;
        var removed = 0;

        while (i < trimmed.Length && removed < wordCount)
        {
            while (i < trimmed.Length && char.IsWhiteSpace(trimmed[i]))
            {
                i++;
            }

            while (i < trimmed.Length && !char.IsWhiteSpace(trimmed[i]))
            {
                i++;
            }

            removed++;
        }

        while (i < trimmed.Length && (char.IsWhiteSpace(trimmed[i]) || trimmed[i] is ',' or ':'))
        {
            i++;
        }

        return trimmed[i..];
    }
}
