using System;
using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class MicrophoneSelectorTests
{
    private static AudioDevice Dev(string id, bool isDefault = false, bool isComms = false, bool active = true)
        => new(id, $"Device {id}", active, isDefault, isComms);

    [Fact]
    public void Saved_device_present_is_used()
    {
        var devices = new[] { Dev("a"), Dev("b", isDefault: true), Dev("c", isComms: true) };

        var selection = MicrophoneSelector.Select(devices, savedId: "a", defaultId: "b", communicationsId: "c");

        Assert.Equal("a", selection.Device!.Id);
        Assert.Contains("saved", selection.Reason);
    }

    [Fact]
    public void Saved_missing_falls_back_to_communications()
    {
        var devices = new[] { Dev("b", isDefault: true), Dev("c", isComms: true) };

        var selection = MicrophoneSelector.Select(devices, savedId: "gone", defaultId: "b", communicationsId: "c");

        Assert.Equal("c", selection.Device!.Id);
        Assert.Contains("communications", selection.Reason);
    }

    [Fact]
    public void No_saved_preference_prefers_communications()
    {
        var devices = new[] { Dev("b", isDefault: true), Dev("c", isComms: true) };

        var selection = MicrophoneSelector.Select(devices, savedId: null, defaultId: "b", communicationsId: "c");

        Assert.Equal("c", selection.Device!.Id);
    }

    [Fact]
    public void Communications_missing_falls_back_to_default()
    {
        var devices = new[] { Dev("b", isDefault: true) };

        var selection = MicrophoneSelector.Select(devices, savedId: "gone", defaultId: "b", communicationsId: "no-comms");

        Assert.Equal("b", selection.Device!.Id);
        Assert.Contains("default input", selection.Reason);
    }

    [Fact]
    public void Default_missing_falls_back_to_first_active()
    {
        var devices = new[] { Dev("x"), Dev("y") };

        var selection = MicrophoneSelector.Select(devices, savedId: null, defaultId: "no-default", communicationsId: "no-comms");

        Assert.Equal("x", selection.Device!.Id);
        Assert.Contains("first available", selection.Reason);
    }

    [Fact]
    public void No_active_devices_returns_none_with_clear_reason()
    {
        var selection = MicrophoneSelector.Select(Array.Empty<AudioDevice>(), "a", "b", "c");

        Assert.Null(selection.Device);
        Assert.False(selection.HasDevice);
        Assert.Contains("no active", selection.Reason);
    }

    [Fact]
    public void Inactive_saved_device_is_skipped()
    {
        var devices = new[] { Dev("a", active: false), Dev("c", isComms: true) };

        var selection = MicrophoneSelector.Select(devices, savedId: "a", defaultId: null, communicationsId: "c");

        Assert.Equal("c", selection.Device!.Id);
    }
}
