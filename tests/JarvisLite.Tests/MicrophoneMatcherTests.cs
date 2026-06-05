using System.Collections.Generic;
using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class MicrophoneMatcherTests
{
    private static readonly IReadOnlyList<AudioDevice> Devices = new[]
    {
        new AudioDevice("1", "Headset (AirPods Pro Hands-Free)", true, false, true),
        new AudioDevice("2", "Microphone Array (Intel® Smart Sound Technology for Digital Microphones)", true, true, false),
        new AudioDevice("3", "Microphone (H iPhone Hands-Free HF Audio)", true, false, false),
    };

    [Theory]
    [InlineData("airpods", "1")]
    [InlineData("air pods", "1")]
    [InlineData("laptop", "2")]
    [InlineData("built in", "2")]
    [InlineData("internal microphone", "2")]
    [InlineData("iphone", "3")]
    public void Matches_by_alias_or_name(string phrase, string expectedId)
    {
        Assert.Equal(expectedId, MicrophoneMatcher.Match(phrase, Devices)!.Id);
    }

    [Fact]
    public void Matches_by_direct_name_substring()
    {
        Assert.Equal("2", MicrophoneMatcher.Match("microphone array", Devices)!.Id);
    }

    [Fact]
    public void Unknown_phrase_returns_null()
    {
        Assert.Null(MicrophoneMatcher.Match("bluetooth speaker xyz", Devices));
    }

    [Fact]
    public void Empty_device_list_returns_null()
    {
        Assert.Null(MicrophoneMatcher.Match("airpods", new List<AudioDevice>()));
    }
}
