using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JarvisLite.App.Logging;
using JarvisLite.App.Workflow;
using JarvisLite.Core;
using JarvisLite.Core.Abstractions;
using JarvisLite.Core.Workflow;
using JarvisLite.Platform.Input;

namespace JarvisLite.App;

/// <summary>One executed command, surfaced in the panel's "Recent commands" list.</summary>
public sealed record CommandRecord(DateTime Time, string Transcript, Intent Intent, string Detail, string Outcome, bool Ok, bool Routed = false);

/// <summary>
/// The application brain. Owns the wake -> capture -> parse -> dispatch pipeline and exposes the
/// same actions to the tray and panel so the tool is fully usable by clicking, even with no mic.
/// All speech/window work happens off the UI thread; UI updates arrive via <see cref="StateChanged"/>.
/// </summary>
public sealed class AppController : IDisposable
{
    private const int RecentLimit = 10;

    private readonly AppSettings _settings;
    private readonly AppLogger _log;
    private readonly IWakeWordService _wake;
    private readonly ISpeechCaptureService _capture;
    private readonly IClaudeWindowService _windows;
    private readonly IClaudeLauncher _launcher;
    private readonly ITextInjectionService _injection;
    private readonly IHotkeyService _hotkey;
    private readonly IAudioDeviceService _audio;
    private readonly object _audioGate = new();
    private string? _attachedMicId;

    private readonly LocalNotesStore _notes;
    private readonly StateMemoryService _state;
    private readonly IClipboardService _clipboard;
    private readonly CaptureCancelHook _cancelHook;
    private readonly WorkflowCommandRouter _workflow;
    private volatile CancellationTokenSource? _activeCapture;
    private (string? Title, string? Project) _captureContext;

    private readonly LinkedList<CommandRecord> _recent = new();
    private readonly object _recentGate = new();
    // volatile: swapped by ReloadConfig (UI thread) while read by background dispatch threads.
    private volatile ProjectRegistry _registry;
    private volatile CommandParser _parser;
    private int _busy;

    public AppController(
        AppSettings settings,
        ProjectRegistry registry,
        AppLogger log,
        IWakeWordService wake,
        ISpeechCaptureService capture,
        IClaudeWindowService windows,
        IClaudeLauncher launcher,
        ITextInjectionService injection,
        IHotkeyService hotkey,
        IAudioDeviceService audio,
        LocalNotesStore notes,
        StateMemoryService state,
        IClipboardService clipboard,
        CaptureCancelHook cancelHook)
    {
        _settings = settings;
        _registry = registry;
        _log = log;
        _wake = wake;
        _capture = capture;
        _windows = windows;
        _launcher = launcher;
        _injection = injection;
        _hotkey = hotkey;
        _audio = audio;
        _notes = notes;
        _state = state;
        _clipboard = clipboard;
        _cancelHook = cancelHook;
        _parser = new CommandParser(registry, settings.WakePhrase);
        _workflow = new WorkflowCommandRouter(notes, state, clipboard, settings, log,
            RouteToClaude, () => RequestShowPanel?.Invoke());

        _log.DebugEnabled = settings.DebugLogging;
        _wake.WakeDetected += (_, _) => OnWakeDetected();
        _wake.AudioLevel += (_, level) => AudioLevel?.Invoke(this, level);
        _wake.AudioInputApplied += (_, report) => OnAudioInputApplied(report);
        _audio.DevicesChanged += (_, _) => OnDevicesChanged();
        _hotkey.Triggered += (_, _) => TriggerPushToTalk();
        _cancelHook.EscPressed += (_, _) => CancelCapture();
    }

    public event Action<AppState, string>? StateChanged;
    public event Action<CommandRecord>? CommandExecuted;
    public event Action? RequestShowPanel;
    public event Action? MicrophonesChanged;
    public event EventHandler<float>? AudioLevel;

    public AppState CurrentState { get; private set; } = AppState.Sleeping;
    public AppSettings Settings => _settings;
    public ProjectRegistry Registry => _registry;
    public AppLogger Logger => _log;
    public bool SpeechAvailable => _wake.IsAvailable;
    public string EngineStatus => _wake.EngineStatus;
    public string AudioInputStatus => _wake.AudioInputStatus;
    public IReadOnlyList<AudioDevice> Microphones => _audio.ListInputDevices();
    public AudioDevice? SelectedMicrophone => _audio.GetSelectedInputDevice();
    public AudioDevice? DefaultMicrophone => _audio.GetDefaultInputDevice();
    public AudioDevice? CommunicationsMicrophone => _audio.GetDefaultCommunicationsInputDevice();
    public string MicrophoneReason => _audio.SelectionReason;

    // --- Workflow status (for the panel + diagnostics) ---
    public string NotesDirectory => _notes.Directory;
    public TaskSnapshot? CurrentTask => _state.CurrentTask;
    public TaskSnapshot? LastTask => _state.LastTask;
    public int ReadingListCount => _notes.ReadingListCount();
    public IReadOnlyList<JournalEntry> RecentCaptures => _notes.ReadRecentCaptures(5);
    public string? LastClipboardStatus { get; private set; }
    public string? LastWorkflowResult { get; private set; }

    public IReadOnlyList<CommandRecord> RecentCommands
    {
        get
        {
            lock (_recentGate)
            {
                return _recent.ToList();
            }
        }
    }

    public void Start()
    {
        _log.Info("startup", $"JarvisLite starting. Speech: {_wake.EngineStatus}. Projects: {_registry.Count}.");
        _log.Info("audio", $"Input device: {_wake.AudioInputStatus}");
        _attachedMicId = _audio.GetSelectedInputDevice()?.Id;

        if (_wake.IsAvailable && (_settings.AlwaysOnListening || _settings.PushToTalkEnabled))
        {
            _wake.Start();
            _wake.SetWakeEnabled(_settings.AlwaysOnListening);
        }

        if (_settings.PushToTalkEnabled)
        {
            var ok = _hotkey.Register(_settings.PushToTalkHotkey);
            if (ok)
            {
                _log.Info("hotkey", $"Push-to-talk registered: {_settings.PushToTalkHotkey}");
            }
            else
            {
                _log.Warn("hotkey",
                    $"Global hotkey '{_settings.PushToTalkHotkey}' is unavailable (already in use by another app). " +
                    "Change 'pushToTalkHotkey' in settings.json, or use the \"Push to talk\" button in the panel/tray. " +
                    "The wake phrase is unaffected.");
            }
        }

        SetState(InitialState(), _wake.IsAvailable ? "Ready." : "Speech engine unavailable — use the panel buttons.");
    }

    private AppState InitialState() =>
        _wake.IsAvailable && _settings.AlwaysOnListening ? AppState.Sleeping : AppState.Disabled;

    // --- Voice pipeline ---

    private void OnWakeDetected()
    {
        _log.Info("wake", "Wake phrase detected.");
        SetState(AppState.WakeDetected, "Heard the wake phrase.");
        BeginCapture(viaWake: true);
    }

    public void TriggerPushToTalk()
    {
        _log.Info("hotkey", "Push-to-talk activated.");
        BeginCapture(viaWake: false);
    }

    private void BeginCapture(bool viaWake)
    {
        if (!TryAcquireBusy())
        {
            _log.Debug("capture", "Ignored trigger — already busy.");
            return;
        }

        // Snapshot the window the user is in BEFORE any capture/focus change, so local captures can
        // record where the idea came from. Arm Esc-to-cancel for the duration of the capture.
        SnapshotContext();
        _cancelHook.Arm();

        _ = Task.Run(async () =>
        {
            try
            {
                await CaptureAndDispatchAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Error("capture", $"Capture failed: {ex.Message}");
                SetState(AppState.Error, ex.Message);
            }
            finally
            {
                _cancelHook.Disarm();
                ReleaseBusy();
                SetState(InitialState(), "");
            }
        });
    }

    /// <summary>Cancel an in-progress capture (Esc key or the HUD cancel chip). Safe to call any time.</summary>
    public void CancelCapture()
    {
        var cts = _activeCapture;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            _log.Info("capture", "Capture cancelled.");
        }
        catch (ObjectDisposedException)
        {
            // The capture already completed; nothing to cancel.
        }
    }

    private void SnapshotContext()
    {
        try
        {
            var fg = _windows.GetForegroundWindow();
            var title = fg?.Title;
            string? project = null;
            if (!string.IsNullOrWhiteSpace(title))
            {
                project = _registry.Resolve(title!)?.Project.DisplayName;
            }

            _captureContext = (title, project);
        }
        catch
        {
            _captureContext = (null, null);
        }
    }

    // One operation at a time across ALL trigger sources (wake, push-to-talk, panel buttons, text box),
    // so two injections can't interleave on the shared clipboard / target window or clobber each other's state.
    private bool TryAcquireBusy() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    private void ReleaseBusy() => Interlocked.Exchange(ref _busy, 0);

    private async Task CaptureAndDispatchAsync()
    {
        SetState(AppState.Listening, "Listening for a command…");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(_settings.Stt.CaptureTimeoutSeconds + 2));
        _activeCapture = cts;
        Transcript transcript;
        try
        {
            transcript = await _capture.CaptureAsync(cts.Token).ConfigureAwait(false);
        }
        finally
        {
            _activeCapture = null;
        }

        if (transcript.IsEmpty)
        {
            _log.Info("capture", "No command heard.");
            SetState(AppState.Sleeping, "No command heard.");
            return;
        }

        SetState(AppState.Transcribing, "Processing…");
        var command = _parser.Parse(transcript.Text, transcript.Confidence);

        _log.Info("parse",
            $"transcript={AppLogger.Redact(transcript.Text, _settings.FullTranscriptLogging)} " +
            $"conf={transcript.Confidence:0.00} intent={command.Intent} reason=\"{command.MatchReason}\"");

        SetState(AppState.CommandRecognized, $"{command.Intent}");
        Dispatch(command, transcript.Text);
    }

    private void Dispatch(Command command, string rawTranscript)
    {
        SetState(AppState.Working, command.Intent.ToString());

        if (command.HasError)
        {
            Record(command, rawTranscript, command.Error!, ok: false, error: true);
            return;
        }

        // Workflow layer (capture / clipboard / drafting / thinking / state).
        if (WorkflowCommandRouter.Handles(command.Intent))
        {
            var wf = _workflow.Handle(command, new WorkflowContext(_captureContext.Title, _captureContext.Project, rawTranscript));
            LastWorkflowResult = wf.Message;
            if (command.Intent is Intent.ClipboardClean or Intent.ClipboardSummarize
                or Intent.ClipboardTranslate or Intent.ClipboardRewrite)
            {
                LastClipboardStatus = wf.Message;
            }

            Record(command, rawTranscript, wf.Message, wf.Ok, error: false, routed: wf.Routed);
            return;
        }

        var (ok, outcome) = command.Intent switch
        {
            Intent.OpenClaudeDesktop => ExecuteOpenDesktop(),
            Intent.OpenClaudeCodeProject => ExecuteOpenCode(command.ProjectKey!),
            Intent.FocusClaudeProject => ExecuteFocusProject(command.ProjectKey!),
            Intent.ListClaudeWindows => ExecuteListWindows(),
            Intent.ShowProjects => ExecuteShowProjects(),
            Intent.ShowMicrophones => ExecuteShowMicrophones(),
            Intent.RefreshMicrophones => ExecuteRefreshMicrophones(),
            Intent.UseMicrophone => ExecuteUseMicrophone(command.Text ?? ""),
            Intent.TypeIntoCurrentClaude or Intent.PasteIntoCurrentClaude or Intent.SendToCurrentClaude
                => ExecuteInjection(command),
            _ => (false, "Did not understand that command."),
        };

        Record(command, rawTranscript, outcome, ok, error: false);
    }

    // --- Executors (shared by voice and the panel buttons) ---

    private (bool, string) ExecuteOpenDesktop()
    {
        var result = _launcher.OpenClaudeDesktop();
        _log.Info("launch", result.Message);
        return (result.Success, result.Message);
    }

    private (bool, string) ExecuteOpenCode(string key)
    {
        var project = _registry.GetByKey(key);
        if (project is null)
        {
            return (false, $"Unknown project '{key}'.");
        }

        var result = _launcher.OpenClaudeCode(project);
        _log.Info("launch", result.Message);
        return (result.Success, result.Message);
    }

    private (bool, string) ExecuteFocusProject(string key)
    {
        var display = _registry.GetByKey(key)?.DisplayName ?? key;

        var launched = _windows.GetLaunched(key);
        if (launched is { } handle && _windows.Focus(handle))
        {
            return (true, $"Focused {display} (tracked window).");
        }

        var match = _windows.Discover()
            .FirstOrDefault(w => w.Kind == ClaudeWindowKind.Code && string.Equals(w.ProjectKey, key, StringComparison.OrdinalIgnoreCase))
            ?? _windows.Discover().FirstOrDefault(w => string.Equals(w.ProjectKey, key, StringComparison.OrdinalIgnoreCase));

        if (match is not null && _windows.Focus(match.Window.Handle))
        {
            return (true, $"Focused {display}.");
        }

        return (false, $"No Claude Code window for {display}. Say \"open Claude Code in {display}\".");
    }

    private (bool, string) ExecuteListWindows()
    {
        var windows = _windows.Discover();
        RequestShowPanel?.Invoke();
        var summary = windows.Count == 0
            ? "No Claude windows detected."
            : string.Join("; ", windows.Select(w => $"{w.Kind}:{w.ProjectKey ?? "-"} \"{w.Window.Title}\""));
        _log.Info("windows", summary);
        return (true, $"{windows.Count} Claude window(s) detected.");
    }

    private (bool, string) ExecuteShowProjects()
    {
        RequestShowPanel?.Invoke();
        var summary = string.Join(", ", _registry.Projects.Select(p => p.DisplayName));
        _log.Info("projects", $"Configured projects: {summary}");
        return (true, $"{_registry.Count} project(s) configured.");
    }

    private (bool, string) ExecuteShowMicrophones()
    {
        RequestShowPanel?.Invoke();
        var devices = _audio.ListInputDevices();
        var selected = _audio.GetSelectedInputDevice();
        _log.Info("audio", $"Microphones ({devices.Count}): " + string.Join("; ", devices.Select(d =>
            $"{d.Name}{(d.IsDefault ? " [default]" : "")}{(d.IsDefaultCommunications ? " [comms]" : "")}" +
            $"{(selected?.Id == d.Id ? " [selected]" : "")}")));
        return (true, $"{devices.Count} microphone(s); selected: {selected?.Name ?? "none"}.");
    }

    private (bool, string) ExecuteRefreshMicrophones()
    {
        RefreshMicrophones();
        var selected = _audio.GetSelectedInputDevice();
        return (true, $"Refreshed microphones; selected: {selected?.Name ?? "none"}.");
    }

    private (bool, string) ExecuteUseMicrophone(string phrase)
    {
        var devices = _audio.ListInputDevices();
        var match = MicrophoneMatcher.Match(phrase, devices);
        if (match is null)
        {
            var names = devices.Count == 0 ? "(none)" : string.Join(", ", devices.Select(d => d.Name));
            return (false, $"No microphone matches \"{phrase}\". Available: {names}.");
        }

        SetMicrophone(match.Id);
        return (true, $"Microphone set to {match.Name}.");
    }

    private (bool, string) ExecuteInjection(Command command)
    {
        var decision = InjectionPolicy.Decide(command, _settings);
        if (!decision.Proceed)
        {
            _log.Warn("inject", decision.Reason);
            return (false, decision.Reason);
        }

        var target = ResolveTargetWindow();
        if (target is null)
        {
            return (false, "No Claude window found to paste into.");
        }

        _windows.RememberActiveClaude(target.Value);
        _log.Info("inject",
            $"target=0x{target.Value:X} pressEnter={decision.PressEnter} " +
            $"text={AppLogger.Redact(command.Text, _settings.FullTranscriptLogging)} ({decision.Reason})");

        var result = _injection.Inject(command.Text!, target.Value, decision.PressEnter);
        return (result.Success, result.Message);
    }

    private long? ResolveTargetWindow()
    {
        if (string.Equals(_settings.TargetPreference, "claude_desktop", StringComparison.OrdinalIgnoreCase))
        {
            return _windows.Discover().FirstOrDefault(w => w.Kind == ClaudeWindowKind.Desktop)?.Window.Handle;
        }

        if (_windows.LastActiveClaude is { } last && last != 0)
        {
            return last;
        }

        var foreground = _windows.GetForegroundWindow();
        if (foreground is not null)
        {
            var match = _windows.Discover().FirstOrDefault(w => w.Window.Handle == foreground.Handle);
            if (match is not null)
            {
                return match.Window.Handle;
            }
        }

        var all = _windows.Discover();
        return (all.FirstOrDefault(w => w.Kind == ClaudeWindowKind.Desktop) ?? all.FirstOrDefault())?.Window.Handle;
    }

    /// <summary>
    /// Paste a workflow prompt into Claude (never Enter). If no Claude window exists, open Claude Desktop,
    /// wait briefly for it, then paste. Falls back to copying the prompt to the clipboard so it is never lost.
    /// </summary>
    private (bool ok, string message) RouteToClaude(string prompt)
    {
        var target = ResolveTargetWindow();
        if (target is null)
        {
            _log.Info("route", "No Claude window — opening Claude Desktop.");
            var open = _launcher.OpenClaudeDesktop();
            _log.Info("launch", open.Message);
            target = WaitForDesktopWindow(TimeSpan.FromSeconds(6));
            if (target is null)
            {
                _clipboard.SetText(prompt);
                return (false, "Opened Claude Desktop; prompt copied to clipboard (paste when it's ready).");
            }
        }

        _windows.RememberActiveClaude(target.Value);
        var result = _injection.Inject(prompt, target.Value, pressEnter: false);
        if (!result.Success)
        {
            _clipboard.SetText(prompt);
            return (false, $"{result.Message}; prompt copied to clipboard as a fallback.");
        }

        return (true, "Routed prompt into Claude (paste only — review and send).");
    }

    private long? WaitForDesktopWindow(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var desktop = _windows.Discover().FirstOrDefault(w => w.Kind == ClaudeWindowKind.Desktop);
            if (desktop is not null)
            {
                return desktop.Window.Handle;
            }

            Thread.Sleep(250);
        }

        return null;
    }

    // --- Panel / tray actions (run on a background thread, mirror the voice path) ---

    public void OpenProjectCode(string key) => RunAction(Intent.OpenClaudeCodeProject, key, () => ExecuteOpenCode(key));

    public void FocusProjectWindow(string key) => RunAction(Intent.FocusClaudeProject, key, () => ExecuteFocusProject(key));

    public void OpenDesktop() => RunAction(Intent.OpenClaudeDesktop, "claude desktop", ExecuteOpenDesktop);

    public void RunTextCommand(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (!TryAcquireBusy())
        {
            _log.Info("busy", "Ignored text command — another operation is in progress.");
            return;
        }

        var command = _parser.Parse(text);
        _log.Info("manual", $"text command intent={command.Intent} reason=\"{command.MatchReason}\"");
        SnapshotContext();
        _ = Task.Run(() =>
        {
            try
            {
                Dispatch(command, text);
            }
            finally
            {
                ReleaseBusy();
                SetState(InitialState(), "");
            }
        });
    }

    public IReadOnlyList<ClaudeWindow> DiscoverWindows() => _windows.Discover();

    public bool FocusWindow(long handle)
    {
        var ok = _windows.Focus(handle);
        _log.Info("focus", ok ? $"Focused window 0x{handle:X}." : $"Could not focus window 0x{handle:X}.");
        return ok;
    }

    // --- Microphone control (panel + voice) ---

    /// <summary>Choose a microphone (null/empty = automatic). Persists the preference and re-attaches capture.</summary>
    public void SetMicrophone(string? deviceId)
    {
        _settings.Stt.SelectedInputDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        Save();
        _log.Info("audio", _settings.Stt.SelectedInputDeviceId is null
            ? "Microphone preference set to automatic (follow Windows)."
            : $"Microphone preference set: {_settings.Stt.SelectedInputDeviceId}");
        _audio.SetSelectedInputDevice(_settings.Stt.SelectedInputDeviceId); // -> DevicesChanged -> restart capture
    }

    public void RefreshMicrophones()
    {
        _log.Info("audio", "Refreshing input devices.");
        _audio.RefreshDevices();
    }

    private void OnAudioInputApplied(AudioInputReport report)
    {
        _attachedMicId = report.Success ? report.DeviceId : null;

        if (report.Success)
        {
            _log.Info("audio",
                $"Input device: {report.DeviceName} — {report.Reason} " +
                $"(id={report.DeviceId}, {report.SampleRate} Hz, {report.Channels} ch, capture started).");
        }
        else
        {
            _log.Warn("audio",
                $"Input device unavailable: {(string.IsNullOrEmpty(report.DeviceName) ? "(none)" : report.DeviceName)} " +
                $"— {report.Reason}{(report.Error is null ? "" : $" [{report.Error}]")}.");
        }

        MicrophonesChanged?.Invoke();
    }

    private void OnDevicesChanged()
    {
        MicrophonesChanged?.Invoke();

        // Re-attach off the caller's thread (SetSelectedInputDevice may run on the UI thread) and only if
        // the effective device actually changed, so a hot-plug auto-switches without blocking the UI.
        _ = Task.Run(() =>
        {
            lock (_audioGate)
            {
                var selectedId = _audio.GetSelectedInputDevice()?.Id;
                if (!string.Equals(selectedId, _attachedMicId, StringComparison.Ordinal))
                {
                    _log.Info("audio",
                        $"Input devices changed; switching capture to '{_audio.GetSelectedInputDevice()?.Name ?? "(none)"}'.");
                    _wake.RestartAudioInput();
                }
            }

            MicrophonesChanged?.Invoke();
        });
    }

    private void RunAction(Intent intent, string label, Func<(bool, string)> action)
    {
        if (!TryAcquireBusy())
        {
            _log.Info("busy", $"Ignored {intent} — another operation is in progress.");
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                SetState(AppState.Working, intent.ToString());
                var (ok, outcome) = action();
                Push(new CommandRecord(DateTime.Now, label, intent, "(panel)", outcome, ok));
                SetState(ok ? InitialState() : AppState.Error, outcome);
            }
            catch (Exception ex)
            {
                _log.Error("action", ex.Message);
                SetState(AppState.Error, ex.Message);
            }
            finally
            {
                ReleaseBusy();
            }
        });
    }

    // --- Toggles & config ---

    public void SetAlwaysOn(bool enabled)
    {
        _settings.AlwaysOnListening = enabled;
        Save();
        if (enabled && _wake.IsAvailable && !_wake.IsListening)
        {
            _wake.Start();
        }

        _wake.SetWakeEnabled(enabled);
        _log.Info("settings", $"Always-on listening = {enabled}");
        SetState(InitialState(), enabled ? "Always-on listening." : "Wake phrase off.");
    }

    public void SetAutoSend(bool enabled)
    {
        _settings.AutoSendEnabled = enabled;
        Save();
        _log.Info("settings", $"Auto-send = {enabled}");
    }

    public void SetDebugLogging(bool enabled)
    {
        _settings.DebugLogging = enabled;
        _log.DebugEnabled = enabled;
        Save();
        _log.Info("settings", $"Debug logging = {enabled}");
    }

    public event Action<bool>? OverlayEnabledChanged;

    public void SetOverlayEnabled(bool enabled)
    {
        _settings.Workflow.OverlayEnabled = enabled;
        Save();
        _log.Info("settings", $"Recording overlay = {enabled}");
        OverlayEnabledChanged?.Invoke(enabled);
    }

    /// <summary>Open the local notes folder in Explorer (creating it if needed).</summary>
    public void OpenNotesFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(_notes.Directory);
            Process.Start(new ProcessStartInfo(_notes.Directory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("notes", $"Could not open notes folder: {ex.Message}");
        }
    }

    public void ReloadConfig()
    {
        try
        {
            if (_settings.SourcePath is not null)
            {
                var reloaded = AppSettings.Load(_settings.SourcePath);
                CopySettings(reloaded, _settings);
                _log.DebugEnabled = _settings.DebugLogging;
            }

            if (_registry.SourcePath is not null)
            {
                _registry = ProjectRegistry.Load(_registry.SourcePath);
                _parser = new CommandParser(_registry, _settings.WakePhrase);
                if (_windows is JarvisLite.Platform.Windows.Win32WindowService concrete)
                {
                    concrete.UpdateRegistry(_registry);
                }
            }

            _log.Info("config", $"Reloaded config. Projects: {_registry.Count}.");
            RequestShowPanel?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Error("config", $"Reload failed: {ex.Message}");
            SetState(AppState.Error, $"Config reload failed: {ex.Message}");
        }
    }

    public void OpenConfigFile()
    {
        var path = _registry.SourcePath;
        if (path is null || !System.IO.File.Exists(path))
        {
            _log.Warn("config", "No projects.json to open.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("config", $"Could not open config: {ex.Message}");
        }
    }

    public string BuildDiagnostics()
    {
        var sb = new StringBuilder();
        sb.AppendLine("JarvisLite diagnostics");
        sb.AppendLine($"  Time:           {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"  Speech engine:  {_wake.EngineStatus} (available={_wake.IsAvailable}, listening={_wake.IsListening})");
        sb.AppendLine($"  Input device:   {_wake.AudioInputStatus}");
        sb.AppendLine($"  Wake phrase:    \"{_settings.WakePhrase}\"  always-on={_settings.AlwaysOnListening}  ptt={_settings.PushToTalkHotkey}");
        sb.AppendLine($"  Auto-send:      {_settings.AutoSendEnabled}");
        sb.AppendLine($"  Log file:       {_log.FilePath}");

        var mics = _audio.ListInputDevices();
        var selectedMic = _audio.GetSelectedInputDevice();
        sb.AppendLine($"  Microphones ({mics.Count}):");
        foreach (var m in mics)
        {
            var tags = (m.IsDefault ? " [default]" : "") + (m.IsDefaultCommunications ? " [comms]" : "")
                + (selectedMic?.Id == m.Id ? " [SELECTED]" : "");
            sb.AppendLine($"    - {m.Name}{tags}");
        }

        sb.AppendLine($"  Projects ({_registry.Count}):");
        foreach (var p in _registry.Projects)
        {
            sb.AppendLine($"    - {p.DisplayName} [{p.Key}] -> {p.Folder} (cmd: {p.DefaultCommand})");
        }

        var windows = _windows.Discover();
        sb.AppendLine($"  Claude windows ({windows.Count}):");
        foreach (var w in windows)
        {
            sb.AppendLine($"    - {w.Kind} project={w.ProjectKey ?? "-"} \"{w.Window.Title}\" [{w.MatchReason}]");
        }

        var fg = _windows.GetForegroundWindow();
        sb.AppendLine($"  Foreground:     {(fg is null ? "-" : $"\"{fg.Title}\" ({fg.ProcessName})")}");

        sb.AppendLine("  Workflow:");
        sb.AppendLine($"    Notes folder:   {_notes.Directory}");
        sb.AppendLine($"    Current task:   {(CurrentTask is { } t ? $"{t.Text}{(string.IsNullOrWhiteSpace(t.Project) ? "" : $" [{t.Project}]")}" : "(none)")}");
        sb.AppendLine($"    Last finished:  {(LastTask is { } l ? l.Text : "(none)")}");
        sb.AppendLine($"    Reading list:   {ReadingListCount} item(s)");
        sb.AppendLine($"    Overlay:        enabled={_settings.Workflow.OverlayEnabled} pos={_settings.Workflow.OverlayPosition}");
        sb.AppendLine($"    Clipboard:      {LastClipboardStatus ?? "(no action yet)"}");
        var recentCaptures = RecentCaptures;
        sb.AppendLine($"    Recent captures ({recentCaptures.Count}):");
        foreach (var capture in recentCaptures)
        {
            sb.AppendLine($"      - {NoteFormatting.Stamp(capture.Timestamp)} [{capture.Type}] {capture.Text}");
        }

        sb.AppendLine("  Recent commands:");
        foreach (var r in RecentCommands)
        {
            sb.AppendLine($"    - {r.Time:HH:mm:ss} {(r.Ok ? "ok " : "err")} {r.Intent}: {r.Outcome}");
        }

        return sb.ToString();
    }

    // --- Helpers ---

    private void Record(Command command, string rawTranscript, string outcome, bool ok, bool error, bool routed = false)
    {
        var display = command.IsInjection
            ? AppLogger.Redact(command.Text, _settings.FullTranscriptLogging)
            : rawTranscript;

        var record = new CommandRecord(DateTime.Now, display, command.Intent, command.MatchReason, outcome, ok, routed);
        Push(record);

        if (error || !ok)
        {
            _log.Warn("command", $"{command.Intent}: {outcome}");
        }
        else
        {
            _log.Info("command", $"{command.Intent}: {outcome}");
        }

        if (error)
        {
            SetState(AppState.Error, outcome);
        }
    }

    private void Push(CommandRecord record)
    {
        lock (_recentGate)
        {
            _recent.AddFirst(record);
            while (_recent.Count > RecentLimit)
            {
                _recent.RemoveLast();
            }
        }

        CommandExecuted?.Invoke(record);
    }

    private void SetState(AppState state, string detail)
    {
        CurrentState = state;
        StateChanged?.Invoke(state, detail);
    }

    private void Save()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            _log.Error("settings", $"Could not save settings: {ex.Message}");
        }
    }

    private static void CopySettings(AppSettings from, AppSettings to)
    {
        to.WakePhrase = from.WakePhrase;
        to.AlwaysOnListening = from.AlwaysOnListening;
        to.AutoSendEnabled = from.AutoSendEnabled;
        to.PushToTalkEnabled = from.PushToTalkEnabled;
        to.PushToTalkHotkey = from.PushToTalkHotkey;
        to.DebugLogging = from.DebugLogging;
        to.FullTranscriptLogging = from.FullTranscriptLogging;
        to.ConfidenceThreshold = from.ConfidenceThreshold;
        to.TargetPreference = from.TargetPreference;
        to.Stt = from.Stt;
        to.Workflow = from.Workflow;
    }

    public void Dispose()
    {
        _hotkey.Dispose();
        _cancelHook.Dispose();
        (_wake as IDisposable)?.Dispose();
        _audio.Dispose();
    }
}
