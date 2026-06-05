using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

/// <summary>
/// Parser coverage for the workflow layer (capture / clipboard / drafting / thinking / state).
/// One+ assertion per command category plus the required edge cases.
/// </summary>
public class CommandParserWorkflowTests
{
    // --- Capture ---

    [Theory]
    [InlineData("capture this: separate solver failure from ambiguous annotation")]
    [InlineData("Hey Claude, log idea: separate solver failure from ambiguous annotation")]
    [InlineData("note this separate solver failure from ambiguous annotation")]
    public void Capture_idea_variants(string transcript)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.CaptureIdea, c.Intent);
        Assert.Equal("separate solver failure from ambiguous annotation", c.Text);
        Assert.False(c.HasError);
    }

    [Fact]
    public void Add_to_reading_list()
    {
        var c = TestData.Parser().Parse("add to my reading list: Kant Lectures on Ethics");

        Assert.Equal(Intent.AddReading, c.Intent);
        Assert.Equal("Kant Lectures on Ethics", c.Text);
    }

    [Theory]
    [InlineData("I just realized: the bridge argument is the weak point")]
    [InlineData("I just realised the bridge argument is the weak point")]
    public void Capture_realization(string transcript)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.CaptureRealization, c.Intent);
        Assert.Equal("the bridge argument is the weak point", c.Text);
    }

    // --- Clipboard ---

    [Theory]
    [InlineData("clean up my clipboard", Intent.ClipboardClean)]
    [InlineData("summarize my clipboard", Intent.ClipboardSummarize)]
    [InlineData("rewrite my clipboard", Intent.ClipboardRewrite)]
    [InlineData("improve my clipboard", Intent.ClipboardRewrite)]
    [InlineData("make my clipboard concise", Intent.ClipboardRewrite)]
    public void Clipboard_structured_commands(string transcript, Intent expected)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(expected, c.Intent);
        Assert.False(c.HasError);
    }

    [Theory]
    [InlineData("translate my clipboard to Vietnamese", "Vietnamese")]
    [InlineData("translate my clipboard to english", "English")]
    public void Clipboard_translate_known_languages(string transcript, string language)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.ClipboardTranslate, c.Intent);
        Assert.Equal(language, c.Language);
        Assert.False(c.HasError);
    }

    [Fact]
    public void Clipboard_translate_unknown_language_surfaces_error()
    {
        var c = TestData.Parser().Parse("translate my clipboard to Klingon");

        Assert.Equal(Intent.ClipboardTranslate, c.Intent);
        Assert.True(c.HasError);
        Assert.Null(c.Language);
        Assert.Contains("Klingon", c.Error);
    }

    // --- Communication drafting ---

    [Fact]
    public void Draft_reply_to_last_email_about_topic()
    {
        var c = TestData.Parser().Parse("draft a reply to my last email about the grant deadline");

        Assert.Equal(Intent.DraftReply, c.Intent);
        Assert.Equal("the grant deadline", c.Text);
    }

    [Fact]
    public void Write_message_parses_person_and_content()
    {
        var c = TestData.Parser().Parse("write a message to Linh: I will send the dataset tonight");

        Assert.Equal(Intent.WriteMessage, c.Intent);
        Assert.Equal("Linh", c.Recipient);
        Assert.Equal("I will send the dataset tonight", c.Text);
    }

    [Fact]
    public void Write_message_supports_saying_separator()
    {
        var c = TestData.Parser().Parse("write a message to the team saying the build is green");

        Assert.Equal(Intent.WriteMessage, c.Intent);
        Assert.Equal("the team", c.Recipient);
        Assert.Equal("the build is green", c.Text);
    }

    [Theory]
    [InlineData("is my tone okay: this is unacceptable and you know it")]
    [InlineData("check my tone: this is unacceptable and you know it")]
    [InlineData("draft this more politely: this is unacceptable and you know it")]
    [InlineData("make this message clearer: this is unacceptable and you know it")]
    public void Tone_check_variants(string transcript)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.ToneCheck, c.Intent);
        Assert.Equal("this is unacceptable and you know it", c.Text);
    }

    // --- Thinking partner ---

    [Theory]
    [InlineData("think through this with me: should this become a full Jarvis", Intent.ThinkThrough)]
    [InlineData("push back on this: this feature should become a full Jarvis", Intent.PushBack)]
    [InlineData("challenge this: this feature should become a full Jarvis", Intent.PushBack)]
    [InlineData("what am I missing about: building this as a Windows app first", Intent.BlindSpot)]
    [InlineData("steelman this: building this as a Windows app first", Intent.Steelman)]
    public void Thinking_partner_modes(string transcript, Intent expected)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(expected, c.Intent);
        Assert.False(string.IsNullOrEmpty(c.Text));
    }

    // --- State awareness ---

    [Fact]
    public void State_current_question()
    {
        var c = TestData.Parser().Parse("what was I working on?");
        Assert.Equal(Intent.StateCurrent, c.Intent);
    }

    [Theory]
    [InlineData("start working on: recording overlay animation")]
    [InlineData("set current task: recording overlay animation")]
    public void State_start_task(string transcript)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.StateStartTask, c.Intent);
        Assert.Equal("recording overlay animation", c.Text);
    }

    [Fact]
    public void State_done_logs_finished_item()
    {
        var c = TestData.Parser().Parse("log what I just finished: microphone selection fix");

        Assert.Equal(Intent.StateDone, c.Intent);
        Assert.Equal("microphone selection fix", c.Text);
    }

    [Fact]
    public void State_done_today_and_morning_briefing()
    {
        Assert.Equal(Intent.StateDoneToday, TestData.Parser().Parse("what did I finish today?").Intent);
        Assert.Equal(Intent.MorningBriefing, TestData.Parser().Parse("morning briefing").Intent);
    }

    // --- Edge cases ---

    [Theory]
    [InlineData("capture this:")]
    [InlineData("log idea: ")]
    [InlineData("push back on this:")]
    [InlineData("start working on:")]
    public void Empty_payload_after_colon_is_unknown(string transcript)
    {
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.Unknown, c.Intent);
        Assert.Null(c.Text);
    }

    [Fact]
    public void Unknown_workflowish_command_is_a_safe_noop()
    {
        var c = TestData.Parser().Parse("reorganize my entire life");

        Assert.Equal(Intent.Unknown, c.Intent);
        Assert.False(c.HasError);
    }

    [Fact]
    public void Mixed_case_and_trailing_punctuation_still_parse()
    {
        var c = TestData.Parser().Parse("Hey Claude, CAPTURE THIS: The Pipeline Should Separate Failures.");

        Assert.Equal(Intent.CaptureIdea, c.Intent);
        // Original casing of the payload is preserved; the trailing period is trimmed.
        Assert.Equal("The Pipeline Should Separate Failures", c.Text);
    }

    [Fact]
    public void Workflow_commands_do_not_collide_with_existing_injection_or_project_intents()
    {
        // Regression guard: the new rules must not change existing behavior.
        Assert.Equal(Intent.OpenClaudeCodeProject, TestData.Parser().Parse("open Claude Code in VietAlpha").Intent);
        Assert.Equal(Intent.SendToCurrentClaude, TestData.Parser().Parse("send this to Claude: run tests").Intent);
        Assert.Equal(Intent.FocusClaudeProject, TestData.Parser().Parse("switch to Claude Code in OpenSource").Intent);
    }
}
