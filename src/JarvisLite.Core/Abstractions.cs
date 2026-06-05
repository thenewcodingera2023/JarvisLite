namespace JarvisLite.Core.Abstractions;

/// <summary>Always-on wake-phrase detector. Implementations may also raise mic level for the UI meter.</summary>
public interface IWakeWordService : IDisposable
{
    event EventHandler? WakeDetected;
    event EventHandler<float>? AudioLevel;

    bool IsAvailable { get; }
    bool IsListening { get; }
    string EngineStatus { get; }

    /// <summary>Human-readable input-device status, e.g. "AirPods Pro Hands-Free — Windows default communications device".</summary>
    string AudioInputStatus { get; }

    void Start();
    void Stop();

    /// <summary>Enable/disable wake-phrase firing without releasing the microphone (always-on toggle).</summary>
    void SetWakeEnabled(bool enabled);

    /// <summary>Re-resolve the selected input device and re-attach the capture stream (restarts cleanly if listening).</summary>
    void RestartAudioInput();

    /// <summary>Raised after each input (re)attachment with the chosen device + format details.</summary>
    event EventHandler<AudioInputReport>? AudioInputApplied;
}

/// <summary>Captures a single command utterance after wake / push-to-talk.</summary>
public interface ISpeechCaptureService
{
    Task<Transcript> CaptureAsync(CancellationToken cancellationToken = default);
}

/// <summary>Discovers and focuses Claude windows, and remembers windows we launched.</summary>
public interface IClaudeWindowService
{
    IReadOnlyList<ClaudeWindow> Discover();

    WindowInfo? GetForegroundWindow();

    bool Focus(long handle);

    /// <summary>Record an authoritative project -> window mapping for a terminal we launched.</summary>
    void RegisterLaunched(string projectKey, long handle);

    long? GetLaunched(string projectKey);

    /// <summary>Remember the most recently targeted/focused Claude window for "current Claude window".</summary>
    void RememberActiveClaude(long handle);

    long? LastActiveClaude { get; }
}

public sealed record LaunchResult(bool Success, string Message, long? WindowHandle = null);

/// <summary>Launches Claude Code in a project folder and focuses/opens Claude Desktop. Never runs dictated text.</summary>
public interface IClaudeLauncher
{
    LaunchResult OpenClaudeCode(ProjectEntry project);

    LaunchResult OpenClaudeDesktop();

    /// <summary>Resolve the real claude executable to run (config path -> PATH -> installed versioned exe).</summary>
    string? ResolveClaudeExecutable(string configuredCommand);
}

public sealed record InjectionResult(bool Success, string Message);

/// <summary>Pastes (and optionally sends) text into a target window via clipboard + synthetic keys.</summary>
public interface ITextInjectionService
{
    InjectionResult Inject(string text, long targetHandle, bool pressEnter);
}

/// <summary>Reads and writes the system clipboard's text (text only; non-text reads return null).</summary>
public interface IClipboardService
{
    /// <summary>Current clipboard text, or null if the clipboard holds no text / is inaccessible.</summary>
    string? GetText();

    /// <summary>Replace the clipboard with <paramref name="text"/>. Returns false if the write failed.</summary>
    bool SetText(string text);
}

/// <summary>A single global push-to-talk hotkey (no admin required).</summary>
public interface IHotkeyService : IDisposable
{
    event EventHandler? Triggered;

    bool Register(string hotkey);
    void Unregister();

    bool IsRegistered { get; }
}

/// <summary>
/// Enumerates Windows audio INPUT (capture) endpoints, exposes the default + default-communications
/// devices, tracks the user's saved preference, resolves the effective device, and fires when devices
/// are added/removed (hot-plug). Output endpoints are never returned.
/// </summary>
public interface IAudioDeviceService : IDisposable
{
    /// <summary>Re-query the OS for current input devices and recompute the effective selection.</summary>
    void RefreshDevices();

    IReadOnlyList<AudioDevice> ListInputDevices();

    AudioDevice? GetDefaultInputDevice();

    AudioDevice? GetDefaultCommunicationsInputDevice();

    /// <summary>The effective device after applying the saved-pref -> comms -> default -> first chain.</summary>
    AudioDevice? GetSelectedInputDevice();

    /// <summary>Why <see cref="GetSelectedInputDevice"/> was chosen (for the diagnostic line).</summary>
    string SelectionReason { get; }

    /// <summary>The user's saved preference id (null/empty = automatic).</summary>
    string? SavedSelectionId { get; }

    /// <summary>Set (and remember in-memory) the preferred device id; null/empty restores automatic.</summary>
    void SetSelectedInputDevice(string? deviceId);

    /// <summary>Raised when input devices change (added/removed/default changed) after re-resolution.</summary>
    event EventHandler? DevicesChanged;
}
