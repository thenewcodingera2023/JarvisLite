namespace JarvisLite.App;

/// <summary>The state the controller broadcasts to the tray + status panel.</summary>
public enum AppState
{
    Disabled,
    Sleeping,
    WakeDetected,
    Listening,
    Transcribing,
    CommandRecognized,
    Working,
    Error,
}

public static class AppStateInfo
{
    public static string Label(AppState state) => state switch
    {
        AppState.Disabled => "Disabled",
        AppState.Sleeping => "Sleeping",
        AppState.WakeDetected => "Wake detected",
        AppState.Listening => "Listening",
        AppState.Transcribing => "Transcribing",
        AppState.CommandRecognized => "Recognized",
        AppState.Working => "Working",
        AppState.Error => "Error",
        _ => state.ToString(),
    };

    /// <summary>Semantic state colour (hex), shared by the tray icon and the panel header dot.</summary>
    public static string Color(AppState state) => state switch
    {
        AppState.Disabled => "#5B6470",
        AppState.Sleeping => "#5B6470",
        AppState.WakeDetected => "#E0A458",
        AppState.Listening => "#4FB6C4",
        AppState.Transcribing => "#6E8BD6",
        AppState.CommandRecognized => "#5FB97A",
        AppState.Working => "#D97757",
        AppState.Error => "#D45D5D",
        _ => "#5B6470",
    };
}
