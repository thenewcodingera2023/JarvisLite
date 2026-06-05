using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class InjectionPolicyTests
{
    private static AppSettings Settings(bool autoSend = true, double threshold = 0.40) =>
        new() { AutoSendEnabled = autoSend, ConfidenceThreshold = threshold };

    [Fact]
    public void Send_with_auto_send_enabled_presses_enter()
    {
        var d = InjectionPolicy.Decide(Intent.SendToCurrentClaude, "run tests", 0.9, Settings(autoSend: true));

        Assert.True(d.Proceed);
        Assert.True(d.PressEnter);
    }

    [Fact]
    public void Send_with_auto_send_disabled_pastes_but_never_presses_enter()
    {
        var d = InjectionPolicy.Decide(Intent.SendToCurrentClaude, "run tests", 0.9, Settings(autoSend: false));

        Assert.True(d.Proceed);
        Assert.False(d.PressEnter);
    }

    [Theory]
    [InlineData(Intent.PasteIntoCurrentClaude)]
    [InlineData(Intent.TypeIntoCurrentClaude)]
    public void Paste_and_type_never_press_enter(Intent intent)
    {
        var d = InjectionPolicy.Decide(intent, "revise the outline", 0.9, Settings(autoSend: true));

        Assert.True(d.Proceed);
        Assert.False(d.PressEnter);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Empty_text_is_refused(string? text)
    {
        var d = InjectionPolicy.Decide(Intent.SendToCurrentClaude, text, 0.9, Settings());

        Assert.False(d.Proceed);
        Assert.False(d.PressEnter);
    }

    [Fact]
    public void Low_confidence_is_refused()
    {
        var d = InjectionPolicy.Decide(Intent.SendToCurrentClaude, "run tests", 0.10, Settings(threshold: 0.40));

        Assert.False(d.Proceed);
        Assert.False(d.PressEnter);
    }

    [Fact]
    public void Non_injection_intent_is_refused()
    {
        var d = InjectionPolicy.Decide(Intent.OpenClaudeDesktop, "anything", 1.0, Settings());

        Assert.False(d.Proceed);
    }

    [Fact]
    public void Decide_from_command_overload_agrees()
    {
        var command = new Command
        {
            Intent = Intent.SendToCurrentClaude,
            Text = "run tests",
            Confidence = 0.95,
        };

        var d = InjectionPolicy.Decide(command, Settings(autoSend: true));

        Assert.True(d.Proceed);
        Assert.True(d.PressEnter);
    }
}
