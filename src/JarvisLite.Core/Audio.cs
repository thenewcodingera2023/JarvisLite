namespace JarvisLite.Core;

/// <summary>A Windows audio input (capture) endpoint. Output endpoints are never represented here.</summary>
public sealed record AudioDevice(
    string Id,
    string Name,
    bool IsActive,
    bool IsDefault,
    bool IsDefaultCommunications);

/// <summary>The chosen microphone plus a human-readable reason (for the diagnostic line).</summary>
public sealed record MicrophoneSelection(AudioDevice? Device, string Reason)
{
    public bool HasDevice => Device is not null;
}

/// <summary>What happened when the speech engine (re)attached an input device — for logging/diagnostics.</summary>
public sealed record AudioInputReport(
    bool Success,
    string DeviceId,
    string DeviceName,
    int SampleRate,
    int Channels,
    string Reason,
    string? Error = null);

/// <summary>
/// Pure microphone-selection policy: saved preference -> Windows default communications input ->
/// Windows default input -> first active device -> none. No OS calls, so it is unit-tested.
/// </summary>
public static class MicrophoneSelector
{
    public static MicrophoneSelection Select(
        IReadOnlyList<AudioDevice> devices, string? savedId, string? defaultId, string? communicationsId)
    {
        var active = devices.Where(d => d.IsActive).ToList();
        if (active.Count == 0)
        {
            return new MicrophoneSelection(null, "no active input devices found");
        }

        if (!string.IsNullOrWhiteSpace(savedId))
        {
            var saved = active.FirstOrDefault(d => d.Id == savedId);
            if (saved is not null)
            {
                return new MicrophoneSelection(saved, "saved microphone preference");
            }
        }

        var savedMissing = !string.IsNullOrWhiteSpace(savedId);

        if (!string.IsNullOrWhiteSpace(communicationsId))
        {
            var comms = active.FirstOrDefault(d => d.Id == communicationsId);
            if (comms is not null)
            {
                return new MicrophoneSelection(comms, savedMissing
                    ? "saved microphone is gone — using the Windows default communications device"
                    : "Windows default communications device");
            }
        }

        if (!string.IsNullOrWhiteSpace(defaultId))
        {
            var def = active.FirstOrDefault(d => d.Id == defaultId);
            if (def is not null)
            {
                return new MicrophoneSelection(def, "Windows default input device");
            }
        }

        return new MicrophoneSelection(active[0], "first available active input device");
    }
}

/// <summary>
/// Resolves a spoken/typed phrase ("AirPods", "laptop microphone") to a concrete input device by
/// name substring, then by alias keywords. Pure logic, unit-tested.
/// </summary>
public static class MicrophoneMatcher
{
    private static readonly (string Key, string[] Needles)[] Aliases =
    {
        ("airpods", new[] { "airpods" }),
        ("air pods", new[] { "airpods" }),
        ("laptop", new[] { "microphone array", "digital microphone", "built in", "internal", "realtek", "intel" }),
        ("built in", new[] { "microphone array", "digital microphone", "built in", "internal" }),
        ("internal", new[] { "microphone array", "digital microphone", "internal" }),
        ("array", new[] { "microphone array" }),
        ("iphone", new[] { "iphone" }),
        ("headset", new[] { "headset", "hands free" }),
    };

    public static AudioDevice? Match(string phrase, IReadOnlyList<AudioDevice> devices)
    {
        var n = ProjectRegistry.Normalize(phrase);
        if (n.Length == 0 || devices.Count == 0)
        {
            return null;
        }

        // 1) Direct: the phrase appears in a device name.
        var direct = devices.FirstOrDefault(d => ProjectRegistry.Normalize(d.Name).Contains(n));
        if (direct is not null)
        {
            return direct;
        }

        // 2) Alias keyword -> candidate needles.
        foreach (var (key, needles) in Aliases)
        {
            if (!n.Contains(key))
            {
                continue;
            }

            foreach (var needle in needles)
            {
                var match = devices.FirstOrDefault(
                    d => ProjectRegistry.Normalize(d.Name).Contains(ProjectRegistry.Normalize(needle)));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }
}
