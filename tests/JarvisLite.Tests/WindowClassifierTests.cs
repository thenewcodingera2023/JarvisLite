using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class WindowClassifierTests
{
    private static WindowClassifier Classifier() => new(TestData.Registry());

    private static WindowInfo Window(string title, string process, bool visible = true, string cls = "Window") =>
        new(Handle: title.GetHashCode(), Title: title, ClassName: cls, ProcessId: 1234,
            ProcessName: process, ProcessPath: null, IsVisible: visible);

    [Fact]
    public void Claude_desktop_main_window_is_detected()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("Claude", "Claude.exe", cls: "Chrome_WidgetWin_1"),
        });

        var c = Assert.Single(classified);
        Assert.Equal(ClaudeWindowKind.Desktop, c.Kind);
    }

    [Fact]
    public void Claude_desktop_helper_processes_without_a_title_are_ignored()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("", "claude.exe"),                 // helper: no window title
            Window("Claude", "claude.exe", visible: false), // not visible
        });

        Assert.Empty(classified);
    }

    [Fact]
    public void Launched_terminal_is_matched_by_tag()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("Claude Code — VietAlpha [jarvislite:vietalpha]", "WindowsTerminal.exe"),
        });

        var c = Assert.Single(classified);
        Assert.Equal(ClaudeWindowKind.Code, c.Kind);
        Assert.Equal("vietalpha", c.ProjectKey);
        Assert.Contains("tag", c.MatchReason);
    }

    [Fact]
    public void Terminal_with_claude_in_title_is_code_even_without_project()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("claude — ~", "powershell.exe"),
        });

        var c = Assert.Single(classified);
        Assert.Equal(ClaudeWindowKind.Code, c.Kind);
        Assert.Null(c.ProjectKey);
    }

    [Fact]
    public void Terminal_titled_after_a_project_is_matched()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("VietAlpha", "WindowsTerminal.exe"),
        });

        var c = Assert.Single(classified);
        Assert.Equal(ClaudeWindowKind.Code, c.Kind);
        Assert.Equal("vietalpha", c.ProjectKey);
    }

    [Fact]
    public void Unrelated_windows_are_excluded()
    {
        var classified = Classifier().Classify(new[]
        {
            Window("Inbox - Outlook", "outlook.exe"),
            Window("Documents", "powershell.exe"),       // terminal, but no claude / project signal
            Window("README.md - Notepad", "notepad.exe"),
        });

        Assert.Empty(classified);
    }
}
