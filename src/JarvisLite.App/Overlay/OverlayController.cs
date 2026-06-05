using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace JarvisLite.App.Overlay;

/// <summary>
/// Owns the recording HUD window and drives it from the controller's events. The HUD appears the
/// moment a capture starts (wake or hotkey), tracks the pipeline (listening → capturing → transcribing
/// → recognized), then flashes the terminal result (saved / routed / error) and auto-hides. It never
/// activates, so it cannot steal focus from the app the user is typing in. All window access is
/// marshaled to the UI thread.
/// </summary>
public sealed class OverlayController : IDisposable
{
    private const double FlashMs = 1700;
    private const double CaptureLevelThreshold = 0.12;

    private readonly AppController _controller;
    private readonly RecordingOverlayWindow _window;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _hideTimer;

    private bool _enabled;
    private bool _flashing;   // showing a terminal result; ignore Sleeping until the flash auto-hides
    private bool _capturing;  // crossed into the capturing (live-meter) sub-state this session

    public OverlayController(AppController controller)
    {
        _controller = controller;
        _dispatcher = System.Windows.Application.Current.Dispatcher;
        _enabled = controller.Settings.Workflow.OverlayEnabled;

        _window = new RecordingOverlayWindow();
        _window.CancelRequested += (_, _) => _controller.CancelCapture();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FlashMs) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            _flashing = false;
            HideNow();
        };

        controller.StateChanged += OnStateChanged;
        controller.AudioLevel += OnAudioLevel;
        controller.CommandExecuted += OnCommandExecuted;
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled)
        {
            _dispatcher.BeginInvoke(HideNow);
        }
    }

    // --- Event handlers (marshaled to the UI thread) ---

    private void OnStateChanged(AppState state, string detail) =>
        _dispatcher.BeginInvoke(() => HandleState(state, detail));

    private void HandleState(AppState state, string detail)
    {
        if (!_enabled)
        {
            return;
        }

        switch (state)
        {
            case AppState.WakeDetected:
            case AppState.Listening:
                _flashing = false;
                _capturing = false;
                _hideTimer.Stop();
                Show(OverlayState.Listening, "say a command…");
                break;
            case AppState.Transcribing:
                _flashing = false;
                _hideTimer.Stop();
                Show(OverlayState.Transcribing, "transcribing…");
                break;
            case AppState.CommandRecognized:
            case AppState.Working:
                if (!_flashing)
                {
                    _hideTimer.Stop();
                    Show(OverlayState.Recognized, Pretty(detail));
                }

                break;
            case AppState.Error:
                Flash(OverlayState.Error, string.IsNullOrWhiteSpace(detail) ? "error" : detail);
                break;
            case AppState.Sleeping:
            case AppState.Disabled:
                if (!_flashing)
                {
                    HideNow();
                }

                break;
        }
    }

    private void OnAudioLevel(object? sender, float level) =>
        _dispatcher.BeginInvoke(() =>
        {
            if (!_enabled || _flashing || !_window.IsVisible)
            {
                return;
            }

            if (level > CaptureLevelThreshold && !_capturing)
            {
                _capturing = true;
                _window.Apply(OverlayState.Capturing, "capturing…");
            }

            if (_capturing)
            {
                _window.SetLevel(level);
            }
        });

    private void OnCommandExecuted(CommandRecord record) =>
        _dispatcher.BeginInvoke(() =>
        {
            // Only confirm in the HUD for an active voice/hotkey session (panel clicks don't pop the HUD).
            if (!_enabled || !_window.IsVisible)
            {
                return;
            }

            var state = !record.Ok
                ? OverlayState.Error
                : record.Routed ? OverlayState.Routed : OverlayState.Success;
            Flash(state, record.Outcome);
        });

    // --- Window helpers ---

    private void Show(OverlayState state, string detail)
    {
        _window.Apply(state, detail);
        ShowNoActivate();
        Reposition();
    }

    private void Flash(OverlayState state, string detail)
    {
        _flashing = true;
        _capturing = false;
        _window.Apply(state, Truncate(detail, 64));
        ShowNoActivate();
        Reposition();
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void ShowNoActivate()
    {
        if (!_window.IsVisible)
        {
            _window.Show();   // ShowActivated=False + WS_EX_NOACTIVATE => no focus theft
        }

        _window.Topmost = true;
    }

    private void HideNow()
    {
        _capturing = false;
        if (_window.IsVisible)
        {
            _window.Hide();
        }
    }

    /// <summary>Anchor the HUD on the monitor under the cursor, honoring the position setting + DPI.</summary>
    private void Reposition()
    {
        _window.UpdateLayout();

        var scaleX = 1.0;
        var scaleY = 1.0;
        var source = PresentationSource.FromVisual(_window);
        if (source?.CompositionTarget is { } ct)
        {
            scaleX = ct.TransformToDevice.M11;
            scaleY = ct.TransformToDevice.M22;
        }

        var wa = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        double left = wa.Left / scaleX, top = wa.Top / scaleY;
        double right = wa.Right / scaleX, bottom = wa.Bottom / scaleY;
        double w = _window.ActualWidth, h = _window.ActualHeight;
        const double margin = 8;

        var (x, y) = _controller.Settings.Workflow.OverlayPosition?.ToLowerInvariant() switch
        {
            "top_center" => (left + (((right - left) - w) / 2), top + margin),
            "bottom_center" => (left + (((right - left) - w) / 2), bottom - h - margin),
            _ => (right - w - margin, bottom - h - margin), // bottom_right (default)
        };

        _window.Left = x;
        _window.Top = y;
    }

    private static string Pretty(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return "";
        }

        // "CaptureIdea" -> "Capture Idea" for the HUD caption.
        return System.Text.RegularExpressions.Regex.Replace(detail, "(?<=[a-z])(?=[A-Z])", " ");
    }

    private static string Truncate(string value, int max) =>
        string.IsNullOrEmpty(value) || value.Length <= max ? value ?? "" : value[..max] + "…";

    public void Dispose()
    {
        _hideTimer.Stop();
        _controller.StateChanged -= OnStateChanged;
        _controller.AudioLevel -= OnAudioLevel;
        _controller.CommandExecuted -= OnCommandExecuted;
        _window.Close();
    }
}
