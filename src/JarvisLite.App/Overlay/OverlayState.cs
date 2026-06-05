namespace JarvisLite.App.Overlay;

/// <summary>The visual states of the recording/status HUD. Distinct from <see cref="AppState"/> so the
/// HUD can show terminal result flavors (saved vs routed vs error) that the pipeline state lacks.</summary>
public enum OverlayState
{
    Hidden,
    Listening,
    Capturing,
    Transcribing,
    Recognized,
    Success,   // local action completed (saved / cleaned / set)
    Routed,    // prompt pasted into Claude
    Error,
}

public static class OverlayStateInfo
{
    public static string Label(OverlayState state) => state switch
    {
        OverlayState.Listening => "LISTENING",
        OverlayState.Capturing => "CAPTURING",
        OverlayState.Transcribing => "TRANSCRIBING",
        OverlayState.Recognized => "RECOGNIZED",
        OverlayState.Success => "SAVED",
        OverlayState.Routed => "ROUTED → CLAUDE",
        OverlayState.Error => "ERROR",
        _ => "",
    };

    /// <summary>Accent hex per state, aligned with the tray/panel semantic palette in <see cref="AppStateInfo"/>.</summary>
    public static string Color(OverlayState state) => state switch
    {
        OverlayState.Listening => "#4FB6C4",
        OverlayState.Capturing => "#4FB6C4",
        OverlayState.Transcribing => "#6E8BD6",
        OverlayState.Recognized => "#5FB97A",
        OverlayState.Success => "#5FB97A",
        OverlayState.Routed => "#D97757",
        OverlayState.Error => "#D45D5D",
        _ => "#5B6470",
    };

    /// <summary>Map the controller's pipeline state to a HUD state (terminal flavors set explicitly elsewhere).</summary>
    public static OverlayState FromAppState(AppState state) => state switch
    {
        AppState.WakeDetected => OverlayState.Listening,
        AppState.Listening => OverlayState.Capturing,
        AppState.Transcribing => OverlayState.Transcribing,
        AppState.CommandRecognized => OverlayState.Recognized,
        AppState.Working => OverlayState.Recognized,
        AppState.Error => OverlayState.Error,
        _ => OverlayState.Hidden,
    };
}
