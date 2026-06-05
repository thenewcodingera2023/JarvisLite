using System.Text.Json;
using System.Text.Json.Serialization;

namespace JarvisLite.Core;

public sealed class SttSettings
{
    /// <summary>Speech engine id. "system.speech" is the in-box offline default.</summary>
    public string Engine { get; set; } = "system.speech";

    public string Culture { get; set; } = "en-US";

    /// <summary>Minimum confidence for the wake phrase to fire (separate from command confidence).</summary>
    public double WakeConfidenceThreshold { get; set; } = 0.6;

    /// <summary>Seconds to wait for a command after the wake phrase before returning to sleep.</summary>
    public double CaptureTimeoutSeconds { get; set; } = 7.0;

    /// <summary>Preferred input device id (MMDevice id). Null/empty = follow the Windows default.</summary>
    public string? SelectedInputDeviceId { get; set; }
}

/// <summary>Recording-HUD + workflow-layer settings.</summary>
public sealed class WorkflowSettings
{
    /// <summary>Show the on-screen recording/status HUD on capture and command results.</summary>
    public bool OverlayEnabled { get; set; } = true;

    /// <summary>HUD anchor: "bottom_right" (default), "bottom_center", or "top_center".</summary>
    public string OverlayPosition { get; set; } = "bottom_right";

    /// <summary>Keep a recoverable history of clipboard text replaced by local transforms.</summary>
    public bool ClipboardHistoryEnabled { get; set; } = true;

    /// <summary>Override the notes folder. Null/empty = %APPDATA%\JarvisLite\notes.</summary>
    public string? NotesFolder { get; set; }
}

/// <summary>
/// User-editable application settings, persisted as camelCase JSON under %APPDATA%\JarvisLite.
/// All speech/window behaviour is configurable here; nothing security-relevant lives in code only.
/// </summary>
public sealed class AppSettings
{
    public string WakePhrase { get; set; } = "hey claude";

    public bool AlwaysOnListening { get; set; } = true;

    /// <summary>Global kill-switch. When false, Enter is NEVER pressed, even for "send ..." commands.</summary>
    public bool AutoSendEnabled { get; set; } = true;

    public bool PushToTalkEnabled { get; set; } = true;

    public string PushToTalkHotkey { get; set; } = "Ctrl+Shift+Enter";

    public bool DebugLogging { get; set; } = false;

    /// <summary>When false (default), dictated text is redacted from logs; only length + intent are recorded.</summary>
    public bool FullTranscriptLogging { get; set; } = false;

    /// <summary>Below this command confidence, injection is refused.</summary>
    public double ConfidenceThreshold { get; set; } = 0.40;

    /// <summary>"last_active_claude" or "claude_desktop" — which window injection targets by default.</summary>
    public string TargetPreference { get; set; } = "last_active_claude";

    public SttSettings Stt { get; set; } = new();

    public WorkflowSettings Workflow { get; set; } = new();

    [JsonIgnore]
    public string? SourcePath { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings { SourcePath = path };
        }

        var json = File.ReadAllText(path);
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        settings.SourcePath = path;
        return settings;
    }

    public void Save(string? path = null)
    {
        path ??= SourcePath ?? throw new InvalidOperationException("No settings path provided.");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        SourcePath = path;
    }
}
