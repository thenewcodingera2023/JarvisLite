using System;
using System.IO;

namespace JarvisLite.App;

/// <summary>Canonical on-disk locations. User config + logs live under %APPDATA%\JarvisLite.</summary>
public static class AppPaths
{
    public static string BaseDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JarvisLite");

    public static string ProjectsPath => Path.Combine(BaseDir, "projects.json");

    public static string SettingsPath => Path.Combine(BaseDir, "settings.json");

    public static string LogsDir => Path.Combine(BaseDir, "logs");

    /// <summary>Default local working-memory folder (overridable via settings.workflow.notesFolder).</summary>
    public static string NotesDir => Path.Combine(BaseDir, "notes");

    /// <summary>state.json lives alongside the markdown notes so the whole working memory is one folder.</summary>
    public static string StatePath => Path.Combine(NotesDir, "state.json");

    public static string ClipboardHistoryPath => Path.Combine(NotesDir, "clipboard-history.jsonl");

    /// <summary>Resolve the effective notes folder, honoring a non-empty override.</summary>
    public static string ResolveNotesDir(string? overrideDir) =>
        string.IsNullOrWhiteSpace(overrideDir) ? NotesDir : overrideDir!;

    /// <summary>Example configs shipped next to the executable (config\*.example.json).</summary>
    public static string ExampleDir => Path.Combine(AppContext.BaseDirectory, "config");
}
