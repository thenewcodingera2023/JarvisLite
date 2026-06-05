using JarvisLite.Core;
using Xunit;

namespace JarvisLite.Tests;

public class ProjectRegistryTests
{
    [Theory]
    [InlineData("vietalpha", "vietalpha")]
    [InlineData("VietAlpha", "vietalpha")]
    [InlineData("open source", "vietalpha")]
    [InlineData("opensource", "vietalpha")]
    [InlineData("viet alpha", "vietalpha")]
    [InlineData("csi", "csi-page")]
    [InlineData("csi page", "csi-page")]
    [InlineData("CSI Page", "csi-page")]
    [InlineData("cs inspiration page", "csi-page")]
    public void Resolve_matches_aliases_and_display_names(string phrase, string expectedKey)
    {
        var match = TestData.Registry().Resolve(phrase);

        Assert.NotNull(match);
        Assert.Equal(expectedKey, match!.Project.Key);
    }

    [Fact]
    public void Resolve_is_case_insensitive_and_ignores_punctuation()
    {
        var match = TestData.Registry().Resolve("  Open-Source!  ");

        Assert.NotNull(match);
        Assert.Equal("vietalpha", match!.Project.Key);
    }

    [Fact]
    public void Resolve_handles_extra_words_via_substring()
    {
        // "csi pages" contains the alias "csi page".
        var match = TestData.Registry().Resolve("csi pages");

        Assert.NotNull(match);
        Assert.Equal("csi-page", match!.Project.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("atlantis")]
    [InlineData("some random project nobody configured")]
    public void Resolve_returns_null_when_nothing_is_close(string phrase)
    {
        Assert.Null(TestData.Registry().Resolve(phrase));
    }

    [Theory]
    [InlineData("urce")]   // tail fragment of "opensource"
    [InlineData("page")]   // fragment of "csi page"/"csipage"
    [InlineData("sour")]
    public void Resolve_rejects_short_low_coverage_fragments(string fragment)
    {
        // These previously scored ~0.86 and could mis-mark unrelated terminals as a project.
        Assert.Null(TestData.Registry().Resolve(fragment));
    }

    [Fact]
    public void GetByKey_and_Count_work()
    {
        var registry = TestData.Registry();

        Assert.Equal(2, registry.Count);
        Assert.Equal("VietAlpha", registry.GetByKey("vietalpha")!.DisplayName);
        Assert.Null(registry.GetByKey("nope"));
    }

    [Fact]
    public void Empty_registry_resolves_to_null()
    {
        Assert.Null(ProjectRegistry.Empty().Resolve("vietalpha"));
    }
}
