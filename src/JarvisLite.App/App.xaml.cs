using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using JarvisLite.App.Overlay;
using JarvisLite.App.Tray;
using JarvisLite.App.ViewModels;
using JarvisLite.App.Views;

namespace JarvisLite.App;

/// <summary>
/// Tray-resident entry point. Starts hidden; the panel opens from the tray (or when a voice command
/// asks for it). Supports a "--diagnostics" console mode that prints a snapshot and exits.
/// </summary>
public partial class App
{
    private AppController? _controller;
    private TrayIconController? _tray;
    private StatusWindow? _window;
    private OverlayController? _overlay;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--diagnostics", StringComparer.OrdinalIgnoreCase))
        {
            RunDiagnostics();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            _controller?.Logger.Error("ui", args.Exception.Message);
            args.Handled = true;
        };

        _controller = Bootstrap.Build();
        var viewModel = new StatusViewModel(_controller);
        _window = new StatusWindow { DataContext = viewModel };
        _tray = new TrayIconController(_controller, ShowPanel, ShutdownApp);
        // The recording/status HUD subscribes to the controller's events and renders on the UI thread.
        _overlay = new OverlayController(_controller);
        _controller.OverlayEnabledChanged += enabled => Dispatcher.BeginInvoke(() => _overlay!.SetEnabled(enabled));

        _controller.RequestShowPanel += () => Dispatcher.Invoke(ShowPanel);
        // SetState is raised on background threads; the WinForms NotifyIcon must be touched on the UI thread.
        _controller.StateChanged += (state, _) => Dispatcher.BeginInvoke(() => _tray!.UpdateState(state));

        _controller.Start();
    }

    private void ShowPanel()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    private void ShutdownApp()
    {
        _tray?.Dispose();
        _controller?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _controller?.Dispose();
        base.OnExit(e);
    }

    private void RunDiagnostics()
    {
        AllocConsole();
        try
        {
            var controller = Bootstrap.Build();
            var text = controller.BuildDiagnostics();
            Console.WriteLine(text);
            File.WriteAllText(Path.Combine(AppPaths.BaseDir, "diagnostics.txt"), text);
            controller.Dispose();
        }
        catch (Exception ex)
        {
            Console.WriteLine("Diagnostics failed: " + ex.Message);
        }

        Console.WriteLine();
        Console.WriteLine("Press Enter to close.");
        Console.ReadLine();
        Shutdown();
    }

    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();
}
