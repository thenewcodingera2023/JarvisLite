using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JarvisLite.Core;

namespace JarvisLite.App.ViewModels;

/// <summary>Backs the status/diagnostics panel. Subscribes to the controller and marshals to the UI thread.</summary>
public sealed class StatusViewModel : INotifyPropertyChanged
{
    private readonly AppController _controller;
    private readonly Dispatcher _dispatcher;

    private string _stateText = "Sleeping";
    private string _stateDetail = "";
    private Brush _stateBrush = Brushes.Gray;
    private double _levelWidth;
    private string _manualCommand = "";
    private string _diagnosticsText = "";
    private string _micStatus = "";
    private bool _alwaysOn;
    private bool _autoSend;
    private bool _debug;
    private bool _overlayEnabled;
    private string _currentTask = "";
    private string _lastDone = "";
    private string _readingCount = "";
    private string _clipboardStatus = "";

    public StatusViewModel(AppController controller)
    {
        _controller = controller;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _alwaysOn = controller.Settings.AlwaysOnListening;
        _autoSend = controller.Settings.AutoSendEnabled;
        _debug = controller.Settings.DebugLogging;
        _overlayEnabled = controller.Settings.Workflow.OverlayEnabled;
        EngineStatus = controller.EngineStatus;

        RefreshCommand = new RelayCommand(RefreshWindows);
        ReloadCommand = new RelayCommand(() => { controller.ReloadConfig(); RefreshAll(); });
        OpenConfigCommand = new RelayCommand(controller.OpenConfigFile);
        DiagnosticsCommand = new RelayCommand(() => DiagnosticsText = controller.BuildDiagnostics());
        PushToTalkCommand = new RelayCommand(controller.TriggerPushToTalk);
        RunCommand = new RelayCommand(() =>
        {
            controller.RunTextCommand(ManualCommand);
            ManualCommand = "";
        });
        FocusWindowCommand = new RelayCommand(p => { if (p is long h) controller.FocusWindow(h); });
        OpenProjectCommand = new RelayCommand(p => { if (p is string k) controller.OpenProjectCode(k); });
        FocusProjectCommand = new RelayCommand(p => { if (p is string k) controller.FocusProjectWindow(k); });
        RefreshMicsCommand = new RelayCommand(controller.RefreshMicrophones);
        AutoMicCommand = new RelayCommand(() => controller.SetMicrophone(null));
        UseMicCommand = new RelayCommand(p => { if (p is string id) controller.SetMicrophone(id); });
        OpenNotesCommand = new RelayCommand(controller.OpenNotesFolder);

        controller.StateChanged += OnStateChanged;
        controller.CommandExecuted += OnCommandExecuted;
        controller.AudioLevel += OnAudioLevel;
        controller.MicrophonesChanged += () => _dispatcher.Invoke(RefreshMicrophones);

        SeedRecent();
        RefreshAll();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<CommandRowVm> Recent { get; } = new();
    public ObservableCollection<WindowRowVm> Windows { get; } = new();
    public ObservableCollection<ProjectRowVm> Projects { get; } = new();
    public ObservableCollection<MicRowVm> Microphones { get; } = new();
    public ObservableCollection<CaptureRowVm> Captures { get; } = new();

    public string EngineStatus { get; }

    public string MicStatus
    {
        get => _micStatus;
        private set => Set(ref _micStatus, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand ReloadCommand { get; }
    public ICommand OpenConfigCommand { get; }
    public ICommand DiagnosticsCommand { get; }
    public ICommand PushToTalkCommand { get; }
    public ICommand RunCommand { get; }
    public ICommand FocusWindowCommand { get; }
    public ICommand OpenProjectCommand { get; }
    public ICommand FocusProjectCommand { get; }
    public ICommand RefreshMicsCommand { get; }
    public ICommand AutoMicCommand { get; }
    public ICommand UseMicCommand { get; }
    public ICommand OpenNotesCommand { get; }

    public string StateText
    {
        get => _stateText;
        private set => Set(ref _stateText, value);
    }

    public string StateDetail
    {
        get => _stateDetail;
        private set => Set(ref _stateDetail, value);
    }

    public Brush StateBrush
    {
        get => _stateBrush;
        private set => Set(ref _stateBrush, value);
    }

    public double LevelWidth
    {
        get => _levelWidth;
        private set => Set(ref _levelWidth, value);
    }

    public string ManualCommand
    {
        get => _manualCommand;
        set => Set(ref _manualCommand, value);
    }

    public string DiagnosticsText
    {
        get => _diagnosticsText;
        private set => Set(ref _diagnosticsText, value);
    }

    public bool AlwaysOn
    {
        get => _alwaysOn;
        set
        {
            if (Set(ref _alwaysOn, value))
            {
                _controller.SetAlwaysOn(value);
            }
        }
    }

    public bool AutoSend
    {
        get => _autoSend;
        set
        {
            if (Set(ref _autoSend, value))
            {
                _controller.SetAutoSend(value);
            }
        }
    }

    public bool Debug
    {
        get => _debug;
        set
        {
            if (Set(ref _debug, value))
            {
                _controller.SetDebugLogging(value);
            }
        }
    }

    public bool OverlayEnabled
    {
        get => _overlayEnabled;
        set
        {
            if (Set(ref _overlayEnabled, value))
            {
                _controller.SetOverlayEnabled(value);
            }
        }
    }

    public string CurrentTask
    {
        get => _currentTask;
        private set => Set(ref _currentTask, value);
    }

    public string LastDone
    {
        get => _lastDone;
        private set => Set(ref _lastDone, value);
    }

    public string ReadingCount
    {
        get => _readingCount;
        private set => Set(ref _readingCount, value);
    }

    public string ClipboardStatus
    {
        get => _clipboardStatus;
        private set => Set(ref _clipboardStatus, value);
    }

    private void OnStateChanged(AppState state, string detail) => _dispatcher.Invoke(() =>
    {
        StateText = AppStateInfo.Label(state);
        StateDetail = detail;
        StateBrush = Brush(AppStateInfo.Color(state));
    });

    private void OnCommandExecuted(CommandRecord record) => _dispatcher.Invoke(() =>
    {
        Recent.Insert(0, ToRow(record));
        while (Recent.Count > 10)
        {
            Recent.RemoveAt(Recent.Count - 1);
        }

        RefreshWindows();
        RefreshWorkflow();
    });

    private void OnAudioLevel(object? sender, float level) => _dispatcher.Invoke(() =>
    {
        LevelWidth = Math.Clamp(level, 0f, 1f) * 120.0;
    });

    private void SeedRecent()
    {
        foreach (var record in _controller.RecentCommands)
        {
            Recent.Add(ToRow(record));
        }
    }

    public void RefreshAll()
    {
        RefreshProjects();
        RefreshWindows();
        RefreshMicrophones();
        RefreshWorkflow();
    }

    private void RefreshWorkflow()
    {
        var task = _controller.CurrentTask;
        CurrentTask = task is null
            ? "(none — say \"start working on: …\")"
            : $"{task.Text}{(string.IsNullOrWhiteSpace(task.Project) ? "" : $"  [{task.Project}]")}";
        LastDone = _controller.LastTask?.Text ?? "—";
        ReadingCount = $"{_controller.ReadingListCount} item(s)";
        ClipboardStatus = _controller.LastClipboardStatus ?? "—";

        Captures.Clear();
        foreach (var capture in _controller.RecentCaptures)
        {
            Captures.Add(new CaptureRowVm
            {
                Time = capture.Timestamp.ToString("MM-dd HH:mm"),
                Type = capture.Type,
                Text = capture.Text,
                TypeBrush = Brush(capture.Type switch
                {
                    "reading" => "#6E8BD6",
                    "realization" => "#E0A458",
                    _ => "#5FB97A",
                }),
            });
        }
    }

    private void RefreshMicrophones()
    {
        MicStatus = _controller.AudioInputStatus;

        var selected = _controller.SelectedMicrophone;
        Microphones.Clear();
        foreach (var mic in _controller.Microphones)
        {
            var tags = new List<string>();
            if (mic.IsDefault)
            {
                tags.Add("default");
            }

            if (mic.IsDefaultCommunications)
            {
                tags.Add("comms");
            }

            var isSelected = selected?.Id == mic.Id;
            Microphones.Add(new MicRowVm
            {
                Id = mic.Id,
                Name = mic.Name,
                Tags = string.Join(" · ", tags),
                IsSelected = isSelected,
                NameBrush = Brush(isSelected ? "#D97757" : "#E6E8EB"),
            });
        }
    }

    private void RefreshProjects()
    {
        Projects.Clear();
        foreach (var p in _controller.Registry.Projects.OrderBy(p => p.DisplayName))
        {
            Projects.Add(new ProjectRowVm { DisplayName = p.DisplayName, Folder = p.Folder, Key = p.Key });
        }
    }

    private void RefreshWindows()
    {
        Windows.Clear();
        foreach (var w in _controller.DiscoverWindows())
        {
            var isDesktop = w.Kind == ClaudeWindowKind.Desktop;
            Windows.Add(new WindowRowVm
            {
                KindLabel = isDesktop ? "DESKTOP" : "CODE",
                KindBrush = Brush(isDesktop ? "#6E8BD6" : "#5FB97A"),
                Project = w.ProjectKey ?? "—",
                Title = w.Window.Title,
                Handle = w.Window.Handle,
            });
        }
    }

    private static CommandRowVm ToRow(CommandRecord record) => new()
    {
        Time = record.Time.ToString("HH:mm:ss"),
        Intent = record.Intent.ToString(),
        Outcome = record.Outcome,
        StatusBrush = Brush(record.Ok ? "#5FB97A" : "#D45D5D"),
    };

    private static Brush Brush(string hex)
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}
