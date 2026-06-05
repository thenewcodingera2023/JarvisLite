using System.Globalization;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using JarvisLite.Core;
using JarvisLite.Core.Abstractions;
using JarvisLite.Platform.Audio;

namespace JarvisLite.Platform.Speech;

/// <summary>
/// Offline wake-word + command capture on the in-box Windows desktop recognizer (System.Speech).
/// One continuous recognition session toggles between two loaded grammars:
///   - a constrained wake-phrase grammar (cheap, reliable, low latency), and
///   - a free-form dictation grammar enabled only while capturing a command.
/// Degrades gracefully: if no recognizer / microphone is present, <see cref="IsAvailable"/> is false
/// and the app keeps running (tray, discovery, manual actions) without speech.
/// </summary>
public sealed class SystemSpeechEngine : IWakeWordService, ISpeechCaptureService
{
    private enum Mode
    {
        Idle,
        Wake,
        Capture,
    }

    private readonly object _gate = new();
    private readonly string _wakePhrase;
    private readonly double _wakeThreshold;
    private readonly TimeSpan _captureTimeout;
    private readonly IAudioDeviceService _audio;

    private SpeechRecognitionEngine? _engine;
    private Grammar? _wakeGrammar;
    private DictationGrammar? _dictation;
    private MicrophoneCaptureStream? _captureStream;
    private bool _audioAttached;

    private Mode _mode = Mode.Idle;
    private bool _recognizing;
    private bool _wakeEnabled;
    private TaskCompletionSource<Transcript>? _capture;
    private Timer? _captureTimer;
    private CancellationTokenRegistration _captureRegistration;

    public SystemSpeechEngine(AppSettings settings, IAudioDeviceService audio)
    {
        _audio = audio;
        _wakePhrase = string.IsNullOrWhiteSpace(settings.WakePhrase) ? "hey claude" : settings.WakePhrase.Trim();
        _wakeThreshold = settings.Stt.WakeConfidenceThreshold;
        _captureTimeout = TimeSpan.FromSeconds(Math.Max(2, settings.Stt.CaptureTimeoutSeconds));
        _wakeEnabled = settings.AlwaysOnListening;
        Initialize(settings.Stt.Culture);
    }

    public event EventHandler? WakeDetected;
    public event EventHandler<float>? AudioLevel;
    public event EventHandler<AudioInputReport>? AudioInputApplied;

    public bool IsAvailable { get; private set; }

    public string EngineStatus { get; private set; } = "not initialised";

    public string AudioInputStatus { get; private set; } = "not initialised";

    public bool IsListening => _recognizing;

    private void Initialize(string culture)
    {
        try
        {
            var recognizer = ChooseRecognizer(culture);
            if (recognizer is null)
            {
                EngineStatus = "no speech recognizer installed (enable Windows Speech Recognition)";
                return;
            }

            _engine = new SpeechRecognitionEngine(recognizer);
            _engine.EndSilenceTimeout = TimeSpan.FromSeconds(0.7);
            _engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1.0);

            var builder = new GrammarBuilder { Culture = recognizer.Culture };
            builder.Append(_wakePhrase);
            _wakeGrammar = new Grammar(builder) { Name = "wake", Enabled = _wakeEnabled };

            _dictation = new DictationGrammar { Name = "dictation", Enabled = false };

            _engine.LoadGrammar(_wakeGrammar);
            _engine.LoadGrammar(_dictation);

            _engine.SpeechRecognized += OnSpeechRecognized;
            // (Mic level comes from MicrophoneCaptureStream, since AudioLevelUpdated does not fire for
            //  a custom input stream.)
            // Clear the flag under the same lock that guards the check-and-set in EnsureRecognizing_NoLock,
            // so a session ending (error/cancel) can't be lost against a concurrent restart. Monitor is
            // reentrant, so this is safe even if RecognizeCompleted fires synchronously from Stop().
            _engine.RecognizeCompleted += (_, _) =>
            {
                lock (_gate)
                {
                    _recognizing = false;
                }
            };

            IsAvailable = true;
            EngineStatus = $"{recognizer.Name} ({recognizer.Culture.Name})";

            ApplyAudioInput_NoLock();
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            EngineStatus = $"unavailable: {ex.Message}";
        }
    }

    /// <summary>Resolve the selected input device and (re)attach a capture stream as the recognizer's input.</summary>
    private void ApplyAudioInput_NoLock()
    {
        if (_engine is null)
        {
            _audioAttached = false;
            return;
        }

        var old = _captureStream;
        _captureStream = null;
        _audioAttached = false;

        var preferred = _audio.GetSelectedInputDevice();
        var preferredReason = _audio.SelectionReason;

        if (preferred is null)
        {
            AudioInputStatus = $"no microphone ({preferredReason})";
            old?.Dispose();
            AudioInputApplied?.Invoke(this, new AudioInputReport(false, "", "", 0, 0, preferredReason, "no active input device"));
            return;
        }

        // Try the preferred device first, then any other active device. A Bluetooth/HFP endpoint that is
        // asleep or in a bad state can refuse to open; falling back keeps the app hearing instead of deaf,
        // and the diagnostic line states which device failed and why.
        var candidates = new List<AudioDevice> { preferred };
        candidates.AddRange(_audio.ListInputDevices().Where(d => d.IsActive && d.Id != preferred.Id));

        string? firstError = null;
        string? firstErrorDetail = null;

        foreach (var candidate in candidates)
        {
            var device = MmDevices.GetById(candidate.Id);
            if (device is null)
            {
                firstError ??= "device could not be opened";
                continue;
            }

            MicrophoneCaptureStream? stream = null;
            try
            {
                stream = new MicrophoneCaptureStream(device);
                stream.LevelChanged += (_, level) => AudioLevel?.Invoke(this, level);
                stream.Start();

                var format = stream.OutputFormat;
                _engine.SetInputToAudioStream(
                    stream, new SpeechAudioFormatInfo(format.SampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));

                _captureStream = stream;
                _audioAttached = true;

                var isPreferred = candidate.Id == preferred.Id;
                var reason = isPreferred
                    ? preferredReason
                    : $"'{preferred.Name}' could not be opened ({firstError}); using this active microphone instead";

                AudioInputStatus = $"{candidate.Name} — {reason}";
                old?.Dispose();
                AudioInputApplied?.Invoke(this,
                    new AudioInputReport(true, candidate.Id, candidate.Name, format.SampleRate, format.Channels, reason));
                return;
            }
            catch (Exception ex)
            {
                stream?.Dispose();
                if (stream is null)
                {
                    try
                    {
                        device.Dispose();
                    }
                    catch
                    {
                        // ignore
                    }
                }

                firstError ??= $"{ex.GetType().Name}: {ex.Message}";
                firstErrorDetail ??= ex.ToString();
            }
        }

        AudioInputStatus = $"{preferred.Name} — capture failed: {firstError}";
        old?.Dispose();
        AudioInputApplied?.Invoke(this,
            new AudioInputReport(false, preferred.Id, preferred.Name, 0, 0, preferredReason, firstErrorDetail ?? firstError));
    }

    public void RestartAudioInput()
    {
        if (!IsAvailable || _engine is null)
        {
            return;
        }

        bool wasListening;
        lock (_gate)
        {
            wasListening = _recognizing;
        }

        // SetInputToAudioStream requires recognition to be stopped first.
        if (wasListening)
        {
            try
            {
                _engine.RecognizeAsyncCancel();
            }
            catch
            {
                // ignore
            }

            WaitForRecognitionStop(TimeSpan.FromSeconds(2));
        }

        lock (_gate)
        {
            _captureTimer?.Dispose();
            _captureTimer = null;
            var pending = _capture;
            _capture = null;
            _captureRegistration.Dispose();
            pending?.TrySetResult(Transcript.Empty);
            _mode = Mode.Idle;

            ApplyAudioInput_NoLock();

            if (wasListening && _audioAttached)
            {
                _mode = Mode.Wake;
                if (_wakeGrammar is not null)
                {
                    _wakeGrammar.Enabled = _wakeEnabled;
                }

                if (_dictation is not null)
                {
                    _dictation.Enabled = false;
                }

                EnsureRecognizing_NoLock();
            }
        }
    }

    private void WaitForRecognitionStop(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                if (!_recognizing)
                {
                    return;
                }
            }

            Thread.Sleep(20);
        }
    }

    private static RecognizerInfo? ChooseRecognizer(string culture)
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        if (installed.Count == 0)
        {
            return null;
        }

        CultureInfo? wanted = null;
        try
        {
            wanted = CultureInfo.GetCultureInfo(culture);
        }
        catch (CultureNotFoundException)
        {
            // Fall through to best-available.
        }

        if (wanted is not null)
        {
            var exact = installed.FirstOrDefault(r => r.Culture.Equals(wanted));
            if (exact is not null)
            {
                return exact;
            }

            var sameLanguage = installed.FirstOrDefault(
                r => r.Culture.TwoLetterISOLanguageName == wanted.TwoLetterISOLanguageName);
            if (sameLanguage is not null)
            {
                return sameLanguage;
            }
        }

        return installed[0];
    }

    public void Start()
    {
        if (!IsAvailable || _engine is null)
        {
            return;
        }

        lock (_gate)
        {
            EnsureRecognizing_NoLock();
            if (_mode == Mode.Idle)
            {
                _mode = Mode.Wake;
            }

            if (_wakeGrammar is not null)
            {
                _wakeGrammar.Enabled = _wakeEnabled;
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _captureTimer?.Dispose();
            _captureTimer = null;
            _mode = Mode.Idle;

            // Release any awaiter so a CaptureAsync in flight at shutdown is not left hanging forever.
            var pending = _capture;
            _capture = null;
            _captureRegistration.Dispose();
            pending?.TrySetResult(Transcript.Empty);

            try
            {
                _engine?.RecognizeAsyncCancel();
            }
            catch
            {
                // ignore
            }

            _recognizing = false;
        }
    }

    /// <summary>Enable/disable wake-phrase firing without stopping the mic (used by the always-on toggle).</summary>
    public void SetWakeEnabled(bool enabled)
    {
        lock (_gate)
        {
            _wakeEnabled = enabled;
            if (_mode == Mode.Wake && _wakeGrammar is not null)
            {
                _wakeGrammar.Enabled = enabled;
            }
        }
    }

    public Task<Transcript> CaptureAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable || _engine is null)
        {
            return Task.FromResult(Transcript.Empty);
        }

        TaskCompletionSource<Transcript> tcs;
        lock (_gate)
        {
            EnsureRecognizing_NoLock();
            if (_mode != Mode.Capture)
            {
                EnterCapture_NoLock();
            }

            tcs = _capture!;

            // Scope the cancellation to THIS capture session only: a token cancelled later must not
            // abort a different, subsequent capture. The registration is disposed on completion.
            _captureRegistration.Dispose();
            if (cancellationToken.CanBeCanceled)
            {
                _captureRegistration = cancellationToken.Register(() =>
                {
                    lock (_gate)
                    {
                        if (_mode == Mode.Capture && ReferenceEquals(_capture, tcs))
                        {
                            CompleteCapture_NoLock(Transcript.Empty);
                        }
                    }
                });
            }
        }

        return tcs.Task;
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result is null)
        {
            return;
        }

        var fireWake = false;
        lock (_gate)
        {
            if (_mode == Mode.Wake)
            {
                if (ReferenceEquals(e.Result.Grammar, _wakeGrammar)
                    && _wakeEnabled
                    && e.Result.Confidence >= _wakeThreshold)
                {
                    EnterCapture_NoLock();
                    fireWake = true;
                }
            }
            else if (_mode == Mode.Capture)
            {
                // Ignore a wake-phrase result that was already in flight when we toggled into capture;
                // only a dictation result should complete a command capture.
                if (!ReferenceEquals(e.Result.Grammar, _wakeGrammar))
                {
                    CompleteCapture_NoLock(new Transcript(e.Result.Text, e.Result.Confidence, TimedOut: false));
                }
            }
        }

        if (fireWake)
        {
            WakeDetected?.Invoke(this, EventArgs.Empty);
        }
    }

    private void EnsureRecognizing_NoLock()
    {
        if (_recognizing || _engine is null || !_audioAttached)
        {
            return;
        }

        _engine.RecognizeAsync(RecognizeMode.Multiple);
        _recognizing = true;
    }

    private void EnterCapture_NoLock()
    {
        _mode = Mode.Capture;
        if (_wakeGrammar is not null)
        {
            _wakeGrammar.Enabled = false;
        }

        if (_dictation is not null)
        {
            _dictation.Enabled = true;
        }

        _capture ??= new TaskCompletionSource<Transcript>(TaskCreationOptions.RunContinuationsAsynchronously);

        _captureTimer?.Dispose();
        _captureTimer = new Timer(_ => OnCaptureTimeout(), null, _captureTimeout, Timeout.InfiniteTimeSpan);
    }

    private void OnCaptureTimeout()
    {
        lock (_gate)
        {
            if (_mode == Mode.Capture)
            {
                CompleteCapture_NoLock(Transcript.Empty);
            }
        }
    }

    private void CompleteCapture_NoLock(Transcript transcript)
    {
        _captureTimer?.Dispose();
        _captureTimer = null;
        _captureRegistration.Dispose();

        if (_dictation is not null)
        {
            _dictation.Enabled = false;
        }

        if (_wakeGrammar is not null)
        {
            _wakeGrammar.Enabled = _wakeEnabled;
        }

        _mode = Mode.Wake;

        var tcs = _capture;
        _capture = null;
        tcs?.TrySetResult(transcript);
    }

    public void Dispose()
    {
        Stop();
        _captureTimer?.Dispose();
        try
        {
            _captureStream?.Dispose();
        }
        catch
        {
            // ignore
        }

        try
        {
            _engine?.Dispose();
        }
        catch
        {
            // ignore
        }
    }
}
