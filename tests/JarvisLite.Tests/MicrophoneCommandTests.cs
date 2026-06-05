using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class MicrophoneCommandTests
{
    [Theory]
    [InlineData("show microphones", Intent.ShowMicrophones)]
    [InlineData("list mics", Intent.ShowMicrophones)]
    [InlineData("what microphones", Intent.ShowMicrophones)]
    [InlineData("refresh microphone", Intent.RefreshMicrophones)]
    [InlineData("refresh microphones", Intent.RefreshMicrophones)]
    public void Mic_control_commands(string text, Intent expected)
    {
        Assert.Equal(expected, TestData.Parser().Parse(text).Intent);
    }

    [Theory]
    [InlineData("use AirPods microphone", "airpods")]
    [InlineData("use the laptop microphone", "laptop")]
    [InlineData("switch microphone to AirPods", "airpods")]
    [InlineData("use microphone laptop", "laptop")]
    public void Use_microphone_extracts_device_phrase(string text, string expectedNormalized)
    {
        var command = TestData.Parser().Parse(text);

        Assert.Equal(Intent.UseMicrophone, command.Intent);
        Assert.Equal(expectedNormalized, ProjectRegistry.Normalize(command.Text!));
    }
}
