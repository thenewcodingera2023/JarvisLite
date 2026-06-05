using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace JarvisLite.App.Overlay;

/// <summary>
/// The recording/status HUD window. Borderless, top-most, and — critically — never activated:
/// <c>WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW</c> are applied so showing it cannot steal keyboard focus
/// from the app the user is typing in. It is not click-through, so the small Esc chip remains
/// clickable as a backup cancel path. All visuals are driven from the UI thread by the controller.
/// </summary>
public partial class RecordingOverlayWindow : System.Windows.Window
{
    // A fixed waveform shape so the 5-bar meter reads as a level meter, scaled by the live audio level.
    private static readonly double[] BarShape = { 0.55, 0.85, 1.0, 0.8, 0.5 };
    private readonly Random _jitter = new();
    private System.Windows.Shapes.Rectangle[] _bars = Array.Empty<System.Windows.Shapes.Rectangle>();

    public RecordingOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        _bars = new[] { Bar0, Bar1, Bar2, Bar3, Bar4 };
    }

    public event EventHandler? CancelRequested;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        var ex = GetWindowLong(helper.Handle, GWL_EXSTYLE);
        SetWindowLong(helper.Handle, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    /// <summary>Render a HUD state. <paramref name="detail"/> is the short mono caption to the right.</summary>
    public void Apply(OverlayState state, string detail)
    {
        StateLabel.Text = OverlayStateInfo.Label(state);
        DetailText.Text = detail ?? "";

        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(OverlayStateInfo.Color(state)));
        StateDot.Fill = brush;
        foreach (var bar in _bars)
        {
            bar.Fill = brush;
        }

        StopPulse();
        StopSweep();

        var active = state is OverlayState.Listening or OverlayState.Capturing or OverlayState.Transcribing;
        CancelChip.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        var terminal = state is OverlayState.Success or OverlayState.Routed or OverlayState.Error;
        Glyph.Visibility = terminal ? Visibility.Visible : Visibility.Collapsed;
        Meter.Visibility = terminal ? Visibility.Hidden : Visibility.Visible;

        if (terminal)
        {
            Glyph.Text = state switch
            {
                OverlayState.Success => "✓",
                OverlayState.Routed => "→",
                _ => "✕",
            };
        }

        switch (state)
        {
            case OverlayState.Listening:
                ResetBars();
                StartPulse();
                break;
            case OverlayState.Capturing:
                StartPulse();
                break;
            case OverlayState.Transcribing:
                ResetBars();
                StartSweep();
                break;
        }
    }

    /// <summary>Drive the level meter from a 0..1 audio level (only visible while capturing).</summary>
    public void SetLevel(double level)
    {
        level = Math.Clamp(level, 0, 1);
        for (var i = 0; i < _bars.Length; i++)
        {
            var jitter = 0.85 + (_jitter.NextDouble() * 0.3);
            _bars[i].Height = 3 + (13 * level * BarShape[i] * jitter);
        }
    }

    private void ResetBars()
    {
        foreach (var bar in _bars)
        {
            bar.Height = 3;
        }
    }

    private void StartPulse() => ((Storyboard)Resources["PulseStoryboard"]).Begin(this, true);

    private void StopPulse()
    {
        ((Storyboard)Resources["PulseStoryboard"]).Stop(this);
        StateDot.Opacity = 1.0;
    }

    private void StartSweep()
    {
        Sweep.Visibility = Visibility.Visible;
        ((Storyboard)Resources["SweepStoryboard"]).Begin(this, true);
    }

    private void StopSweep()
    {
        ((Storyboard)Resources["SweepStoryboard"]).Stop(this);
        Sweep.Visibility = Visibility.Collapsed;
    }

    private void OnCancelClicked(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        CancelRequested?.Invoke(this, EventArgs.Empty);

    // Keep the window from ever taking activation (belt-and-suspenders with the ex-style flags).
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
