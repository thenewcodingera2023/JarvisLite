using System.Text.RegularExpressions;

namespace JarvisLite.Core.Workflow;

/// <summary>
/// The one clipboard transform done locally (no LLM): light, conservative whitespace/formatting
/// normalization. Anything semantic (summarize / translate / rewrite) is routed to Claude instead.
/// Leading indentation is preserved so pasted code is not mangled; only runs of internal whitespace,
/// trailing whitespace, excess blank lines, and line-wrap hyphenation are cleaned.
/// </summary>
public static class TextCleanup
{
    private static readonly Regex LeadAndRest = new(@"^(?<lead>[ \t]*)(?<rest>.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex InnerRuns = new(@"[ \t]{2,}", RegexOptions.Compiled);
    private static readonly Regex ManyBlankLines = new(@"\n{3,}", RegexOptions.Compiled);
    private static readonly Regex HyphenWrap = new(@"(\w)-\n(\w)", RegexOptions.Compiled);
    private static readonly Regex SpaceBeforePunct = new(@"[ \t]+([,.;:!?])", RegexOptions.Compiled);

    public static string Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return "";
        }

        var text = input.Replace("\r\n", "\n").Replace("\r", "\n");
        text = HyphenWrap.Replace(text, "$1$2");          // "exam-\nple" -> "example"
        text = ManyBlankLines.Replace(text, "\n\n");       // collapse 3+ blank lines to one

        var lines = text.Split('\n').Select(CleanLine);
        text = string.Join("\n", lines);

        text = SpaceBeforePunct.Replace(text, "$1");       // " ," -> ","
        return text.Trim();
    }

    private static string CleanLine(string line)
    {
        var m = LeadAndRest.Match(line);
        var lead = m.Groups["lead"].Value;
        var rest = InnerRuns.Replace(m.Groups["rest"].Value, " ").TrimEnd();
        return lead + rest;
    }
}
