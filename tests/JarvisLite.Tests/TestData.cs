using JarvisLite.Core;

namespace JarvisLite.Tests;

/// <summary>Shared fixtures: the two real projects the user works in.</summary>
internal static class TestData
{
    public static ProjectRegistry Registry() => new(new[]
    {
        new ProjectEntry
        {
            Key = "vietalpha",
            DisplayName = "VietAlpha",
            Folder = @"C:\Users\Harry T\Desktop\OpenSource",
            Aliases = new List<string> { "vietalpha", "open source", "opensource", "viet alpha" },
            DefaultCommand = "claude",
        },
        new ProjectEntry
        {
            Key = "csi-page",
            DisplayName = "CSI Page",
            Folder = @"C:\Users\Harry T\Desktop\csi-page",
            Aliases = new List<string> { "csi", "csi page", "cs inspiration page" },
            DefaultCommand = "claude",
        },
    });

    public static CommandParser Parser() => new(Registry());
}
