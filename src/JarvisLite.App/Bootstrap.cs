using System.IO;
using JarvisLite.App.Logging;
using JarvisLite.Core;
using JarvisLite.Core.Workflow;
using JarvisLite.Platform.Audio;
using JarvisLite.Platform.Input;
using JarvisLite.Platform.Speech;
using JarvisLite.Platform.Windows;

namespace JarvisLite.App;

/// <summary>Composition root: ensures config exists, loads it, and wires the service graph by hand.</summary>
public static class Bootstrap
{
    public static AppController Build()
    {
        Directory.CreateDirectory(AppPaths.BaseDir);
        EnsureConfig();

        var settings = AppSettings.Load(AppPaths.SettingsPath);
        settings.SourcePath ??= AppPaths.SettingsPath;

        var registry = ProjectRegistry.Load(AppPaths.ProjectsPath);
        var logger = new AppLogger(AppPaths.LogsDir) { DebugEnabled = settings.DebugLogging };

        var windows = new Win32WindowService(registry);
        var launcher = new ClaudeLauncher(windows);
        var injection = new TextInjectionService(windows);
        var audio = new NAudioDeviceService(settings.Stt.SelectedInputDeviceId);
        var engine = new SystemSpeechEngine(settings, audio);
        var hotkey = new HotkeyService();

        // Workflow layer: local working-memory store + persistent state + clipboard + Esc-cancel hook.
        var notesDir = AppPaths.ResolveNotesDir(settings.Workflow.NotesFolder);
        var notes = new LocalNotesStore(notesDir);
        var state = new StateMemoryService(Path.Combine(notesDir, "state.json"));
        var clipboard = new WindowsClipboardService();
        var cancelHook = new CaptureCancelHook();

        return new AppController(settings, registry, logger, engine, engine, windows, launcher, injection,
            hotkey, audio, notes, state, clipboard, cancelHook);
    }

    private static void EnsureConfig()
    {
        if (!File.Exists(AppPaths.ProjectsPath))
        {
            var example = Path.Combine(AppPaths.ExampleDir, "projects.example.json");
            if (File.Exists(example))
            {
                File.Copy(example, AppPaths.ProjectsPath);
            }
            else
            {
                File.WriteAllText(AppPaths.ProjectsPath, DefaultProjectsJson);
            }
        }

        if (!File.Exists(AppPaths.SettingsPath))
        {
            var example = Path.Combine(AppPaths.ExampleDir, "settings.example.json");
            if (File.Exists(example))
            {
                File.Copy(example, AppPaths.SettingsPath);
            }
            else
            {
                new AppSettings().Save(AppPaths.SettingsPath);
            }
        }
    }

    // Fallback used only if the shipped example file is missing. Mirrors config/projects.example.json.
    private const string DefaultProjectsJson = """
    {
      "vietalpha": {
        "displayName": "VietAlpha",
        "folder": "C:\\Users\\Harry T\\Desktop\\OpenSource",
        "aliases": ["vietalpha", "viet alpha", "open source", "opensource"],
        "defaultCommand": "claude"
      },
      "csi-page": {
        "displayName": "CSI Page",
        "folder": "C:\\Users\\Harry T\\Desktop\\csi-page",
        "aliases": ["csi", "csi page", "cs inspiration page"],
        "defaultCommand": "claude"
      }
    }
    """;
}
