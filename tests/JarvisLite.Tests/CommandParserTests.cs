using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class CommandParserTests
{
    [Fact]
    public void Open_claude_code_in_project()
    {
        var c = TestData.Parser().Parse("open Claude Code in VietAlpha");

        Assert.Equal(Intent.OpenClaudeCodeProject, c.Intent);
        Assert.Equal("vietalpha", c.ProjectKey);
        Assert.False(c.HasError);
    }

    [Fact]
    public void Wake_phrase_is_stripped()
    {
        var c = TestData.Parser().Parse("Hey Claude, open Claude Code in VietAlpha");

        Assert.Equal(Intent.OpenClaudeCodeProject, c.Intent);
        Assert.Equal("vietalpha", c.ProjectKey);
    }

    [Fact]
    public void Open_claude_desktop()
    {
        Assert.Equal(Intent.OpenClaudeDesktop, TestData.Parser().Parse("open Claude Desktop").Intent);
    }

    [Fact]
    public void Switch_to_project_uses_alias()
    {
        var c = TestData.Parser().Parse("switch to Claude Code in OpenSource");

        Assert.Equal(Intent.FocusClaudeProject, c.Intent);
        Assert.Equal("vietalpha", c.ProjectKey);
    }

    [Fact]
    public void Type_this_in_with_colon()
    {
        var c = TestData.Parser().Parse("type this in: audit the latest run");

        Assert.Equal(Intent.TypeIntoCurrentClaude, c.Intent);
        Assert.Equal("audit the latest run", c.Text);
        Assert.False(c.Send);
    }

    [Fact]
    public void Type_this_in_without_colon_works_for_speech()
    {
        // Speech-to-text rarely emits a colon, so the lead-in must also match without one.
        var c = TestData.Parser().Parse("type this in audit the latest run");

        Assert.Equal(Intent.TypeIntoCurrentClaude, c.Intent);
        Assert.Equal("audit the latest run", c.Text);
        Assert.False(c.Send);
    }

    [Fact]
    public void Paste_this_into_claude()
    {
        var c = TestData.Parser().Parse("paste this into Claude: revise the outline");

        Assert.Equal(Intent.PasteIntoCurrentClaude, c.Intent);
        Assert.Equal("revise the outline", c.Text);
        Assert.False(c.Send);
    }

    [Fact]
    public void Send_this_to_current_claude_window_sets_send_flag()
    {
        var c = TestData.Parser().Parse("send this to the current Claude window: run tests");

        Assert.Equal(Intent.SendToCurrentClaude, c.Intent);
        Assert.Equal("run tests", c.Text);
        Assert.True(c.Send);
    }

    [Fact]
    public void Dictation_text_preserves_original_casing()
    {
        var c = TestData.Parser().Parse("send this to Claude: Summarize the Q3 Report");

        Assert.Equal(Intent.SendToCurrentClaude, c.Intent);
        Assert.Equal("Summarize the Q3 Report", c.Text);
    }

    [Fact]
    public void Show_projects_and_list_windows()
    {
        Assert.Equal(Intent.ShowProjects, TestData.Parser().Parse("show projects").Intent);
        Assert.Equal(Intent.ListClaudeWindows, TestData.Parser().Parse("list Claude windows").Intent);
    }

    [Fact]
    public void Unknown_command_is_a_safe_noop()
    {
        var c = TestData.Parser().Parse("make me a sandwich");

        Assert.Equal(Intent.Unknown, c.Intent);
        Assert.False(c.HasError);
        Assert.Null(c.Text);
        Assert.Null(c.ProjectKey);
    }

    [Fact]
    public void Unknown_project_surfaces_error_and_lists_known_projects()
    {
        var c = TestData.Parser().Parse("open Claude Code in Atlantis");

        Assert.Equal(Intent.OpenClaudeCodeProject, c.Intent);
        Assert.True(c.HasError);
        Assert.Null(c.ProjectKey);
        Assert.Contains("VietAlpha", c.Error);
        Assert.Contains("CSI Page", c.Error);
    }

    [Fact]
    public void Confidence_is_passed_through()
    {
        var c = TestData.Parser().Parse("open Claude Desktop", confidence: 0.73);
        Assert.Equal(0.73, c.Confidence, 3);
    }

    [Fact]
    public void Empty_transcript_is_unknown()
    {
        Assert.Equal(Intent.Unknown, TestData.Parser().Parse("").Intent);
        Assert.Equal(Intent.Unknown, TestData.Parser().Parse("   ").Intent);
    }

    [Theory]
    [InlineData("send this to claude")]
    [InlineData("send this to the current claude window")]
    [InlineData("paste this into claude")]
    [InlineData("type this in")]
    public void Dictation_lead_in_with_no_payload_is_unknown_and_never_sends(string transcript)
    {
        // A bare lead-in must NOT fall through and capture its own continuation ("to claude") as text,
        // which would auto-send stray words.
        var c = TestData.Parser().Parse(transcript);

        Assert.Equal(Intent.Unknown, c.Intent);
        Assert.Null(c.Text);
        Assert.False(c.Send);
    }

    [Fact]
    public void Dictation_payload_starting_with_a_lead_in_word_is_preserved()
    {
        // "information" must not be mistaken for the "in" lead-in word.
        var c = TestData.Parser().Parse("type this information for the team");

        Assert.Equal(Intent.TypeIntoCurrentClaude, c.Intent);
        Assert.Equal("information for the team", c.Text);
    }
}
