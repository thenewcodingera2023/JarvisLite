using System.Text.RegularExpressions;

namespace JarvisLite.Core;

/// <summary>
/// Pure classification of enumerated OS windows into Claude surfaces. The platform layer
/// supplies <see cref="WindowInfo"/>s; this decides which are Claude Desktop vs Claude Code
/// and which project (if any) they belong to. No OS calls here, so it is unit-tested with
/// synthetic windows.
/// </summary>
public sealed class WindowClassifier
{
    // Marker we stamp into terminal titles we launch ourselves: "...[jarvislite:vietalpha]".
    private static readonly Regex TagRx =
        new(@"\[jarvislite:(?<key>[a-z0-9\-_]+)\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> TerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "powershell", "pwsh", "cmd", "conhost", "openconsole",
    };

    private readonly ProjectRegistry _registry;

    public WindowClassifier(ProjectRegistry registry) => _registry = registry;

    public IReadOnlyList<ClaudeWindow> Classify(IEnumerable<WindowInfo> windows)
    {
        var results = new List<ClaudeWindow>();

        foreach (var w in windows)
        {
            if (!w.IsVisible || string.IsNullOrWhiteSpace(w.Title))
            {
                // Skip invisible/title-less windows — e.g. Claude Desktop's helper processes.
                continue;
            }

            var process = StripExe(w.ProcessName);

            // Claude Desktop = the Electron app process "claude" that owns a visible, titled top-level window.
            // The Claude Code CLI is also "claude.exe" but never owns its own top-level window (it draws
            // inside a terminal host), so requiring a visible titled window distinguishes the two.
            if (process.Equals("claude", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new ClaudeWindow(w, ClaudeWindowKind.Desktop, null,
                    "process 'claude' owning a visible window"));
                continue;
            }

            if (!TerminalProcesses.Contains(process))
            {
                continue;
            }

            // Authoritative: a terminal we launched and tagged.
            var tag = TagRx.Match(w.Title);
            if (tag.Success)
            {
                var key = tag.Groups["key"].Value.ToLowerInvariant();
                var tagged = _registry.GetByKey(key);
                results.Add(new ClaudeWindow(w, ClaudeWindowKind.Code, tagged?.Key ?? key,
                    $"launch tag [jarvislite:{key}]"));
                continue;
            }

            var titleNorm = ProjectRegistry.Normalize(w.Title);
            var projectMatch = _registry.Resolve(w.Title);

            if (titleNorm.Contains("claude"))
            {
                results.Add(new ClaudeWindow(w, ClaudeWindowKind.Code, projectMatch?.Project.Key,
                    projectMatch is null
                        ? "terminal title contains 'claude'"
                        : $"terminal title contains 'claude' + project {projectMatch.Project.DisplayName}"));
                continue;
            }

            // No "claude" in the title, but the title strongly matches a known project (e.g. a tab titled
            // after the folder). Require a high score to avoid false positives on unrelated terminals.
            if (projectMatch is { Score: >= 0.85 })
            {
                results.Add(new ClaudeWindow(w, ClaudeWindowKind.Code, projectMatch.Project.Key,
                    $"terminal title matches project {projectMatch.Project.DisplayName}"));
            }
        }

        return results;
    }

    private static string StripExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
