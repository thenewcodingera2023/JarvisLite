using System.Text;
using System.Text.Json;

namespace JarvisLite.Core;

/// <summary>A resolved project plus why it matched and how strongly (0..1).</summary>
public sealed record ProjectMatch(ProjectEntry Project, string Reason, double Score);

/// <summary>
/// Loads the editable project registry and resolves spoken phrases to projects via
/// exact / substring / approximate (edit-distance) matching against keys, display names and aliases.
/// Pure logic — no OS calls — so it is fully unit-tested.
/// </summary>
public sealed class ProjectRegistry
{
    private readonly Dictionary<string, ProjectEntry> _byKey;

    public ProjectRegistry(IEnumerable<ProjectEntry> projects)
    {
        _byKey = new Dictionary<string, ProjectEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
        {
            if (!string.IsNullOrWhiteSpace(project.Key))
            {
                _byKey[project.Key] = project;
            }
        }
    }

    public IReadOnlyCollection<ProjectEntry> Projects => _byKey.Values;

    public string? SourcePath { get; private set; }

    public int Count => _byKey.Count;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static ProjectRegistry Load(string path)
    {
        var json = File.ReadAllText(path);
        var raw = JsonSerializer.Deserialize<Dictionary<string, ProjectEntry>>(json, JsonOptions)
                  ?? new Dictionary<string, ProjectEntry>();

        foreach (var (key, entry) in raw)
        {
            entry.Key = key;
        }

        return new ProjectRegistry(raw.Values) { SourcePath = path };
    }

    public static ProjectRegistry Empty() => new(Array.Empty<ProjectEntry>());

    public ProjectEntry? GetByKey(string key) =>
        _byKey.TryGetValue(key, out var project) ? project : null;

    /// <summary>Resolve a spoken phrase to the best project, or null if nothing is close enough.</summary>
    public ProjectMatch? Resolve(string phrase)
    {
        var norm = Normalize(phrase);
        if (norm.Length == 0)
        {
            return null;
        }

        ProjectMatch? best = null;

        foreach (var project in _byKey.Values)
        {
            foreach (var (candidate, label) in Candidates(project))
            {
                var c = Normalize(candidate);
                if (c.Length == 0)
                {
                    continue;
                }

                double score;
                string reason;

                if (c == norm)
                {
                    score = 1.0;
                    reason = $"exact match on {label} \"{candidate}\"";
                }
                else if (norm.Contains(c) && c.Length >= 3)
                {
                    // phrase contains the candidate (e.g. "the csi page" contains alias "csi page")
                    score = 0.86 + 0.1 * c.Length / (double)norm.Length;
                    reason = $"substring match on {label} \"{candidate}\"";
                }
                else if (c.Contains(norm) && norm.Length >= 4 && norm.Length >= 0.6 * c.Length)
                {
                    // Candidate contains the phrase, but only when the phrase covers most of the
                    // candidate (rejects "urce" -> "opensource", "page" -> "csipage"). The score is
                    // capped below the WindowClassifier's 0.85 gate so a fragment cannot mark an
                    // unrelated terminal as a project's Claude Code window.
                    var coverage = norm.Length / (double)c.Length;
                    score = 0.70 + 0.14 * coverage;
                    reason = $"partial match on {label} \"{candidate}\"";
                }
                else
                {
                    var distance = Levenshtein(c, norm);
                    var max = Math.Max(c.Length, norm.Length);
                    var similarity = 1.0 - (double)distance / max;
                    if (similarity < 0.72)
                    {
                        continue;
                    }

                    score = 0.55 * similarity;
                    reason = $"approximate match on {label} \"{candidate}\" (similarity {similarity:0.00})";
                }

                if (best is null || score > best.Score)
                {
                    best = new ProjectMatch(project, reason, Math.Min(score, 1.0));
                }
            }
        }

        return best;
    }

    private static IEnumerable<(string text, string label)> Candidates(ProjectEntry project)
    {
        yield return (project.DisplayName, "display name");
        yield return (project.Key, "key");
        foreach (var alias in project.Aliases)
        {
            yield return (alias, "alias");
        }
    }

    /// <summary>Lowercase, strip punctuation, collapse whitespace. Shared by the parser and classifier.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0 && sb[^1] != ' ')
                {
                    sb.Append(' ');
                }
            }
        }

        return sb.ToString().Trim();
    }

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }

        return d[a.Length, b.Length];
    }
}
