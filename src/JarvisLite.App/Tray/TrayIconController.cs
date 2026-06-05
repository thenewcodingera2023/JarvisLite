using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JarvisLite.App.Tray;

/// <summary>
/// The always-on tray presence: a state-colored icon plus a context menu of toggles and actions.
/// Uses the in-box WinForms NotifyIcon (no extra dependency).
/// </summary>
public sealed class TrayIconController : IDisposable
{
    private readonly AppController _controller;
    private readonly Action _showPanel;
    private readonly NotifyIcon _icon;
    private readonly Dictionary<AppState, Icon> _icons = new();
    private readonly ToolStripMenuItem _alwaysOn;
    private readonly ToolStripMenuItem _autoSend;
    private readonly ToolStripMenuItem _overlay;
    private readonly ToolStripMenuItem _debug;

    public TrayIconController(AppController controller, Action showPanel, Action quit)
    {
        _controller = controller;
        _showPanel = showPanel;

        _alwaysOn = Check("Always-on listening", controller.Settings.AlwaysOnListening, v => controller.SetAlwaysOn(v));
        _autoSend = Check("Auto-send on \"send\"", controller.Settings.AutoSendEnabled, v => controller.SetAutoSend(v));
        _overlay = Check("Recording overlay", controller.Settings.Workflow.OverlayEnabled, v => controller.SetOverlayEnabled(v));
        _debug = Check("Debug logging", controller.Settings.DebugLogging, v => controller.SetDebugLogging(v));

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Open panel", null, (_, _) => _showPanel()) { Font = new Font(SystemFonts.MenuFont!, System.Drawing.FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Show current task", null, (_, _) => ShowCurrentTask()));
        menu.Items.Add(new ToolStripMenuItem("Show recent captures", null, (_, _) => _showPanel()));
        menu.Items.Add(new ToolStripMenuItem("Open notes folder", null, (_, _) => controller.OpenNotesFolder()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_alwaysOn);
        menu.Items.Add(_autoSend);
        menu.Items.Add(_overlay);
        menu.Items.Add(_debug);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Push to talk now", null, (_, _) => controller.TriggerPushToTalk()));
        menu.Items.Add(new ToolStripMenuItem("Open config file", null, (_, _) => controller.OpenConfigFile()));
        menu.Items.Add(new ToolStripMenuItem("Reload config", null, (_, _) => controller.ReloadConfig()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit JarvisLite", null, (_, _) => quit()));

        _icon = new NotifyIcon
        {
            Text = "JarvisLite — starting…",
            Visible = true,
            Icon = IconFor(AppState.Sleeping),
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => _showPanel();
    }

    public void UpdateState(AppState state)
    {
        if (_icon is null)
        {
            return;
        }

        try
        {
            _icon.Icon = IconFor(state);
            var suffix = _controller.SpeechAvailable ? "" : " (no mic)";
            _icon.Text = Truncate($"JarvisLite — {AppStateInfo.Label(state)}{suffix}", 63);
            _alwaysOn.Checked = _controller.Settings.AlwaysOnListening;
            _autoSend.Checked = _controller.Settings.AutoSendEnabled;
            _overlay.Checked = _controller.Settings.Workflow.OverlayEnabled;
            _debug.Checked = _controller.Settings.DebugLogging;
        }
        catch
        {
            // The tray icon may be mid-teardown; ignore.
        }
    }

    private void ShowCurrentTask()
    {
        var task = _controller.CurrentTask;
        var text = task is null
            ? "No current task. Say \"start working on: …\"."
            : $"{task.Text}{(string.IsNullOrWhiteSpace(task.Project) ? "" : $"  [{task.Project}]")}";
        try
        {
            _icon.BalloonTipTitle = "Current task";
            _icon.BalloonTipText = text;
            _icon.ShowBalloonTip(3000);
        }
        catch
        {
            // Balloon tips can fail if notifications are disabled; ignore.
        }
    }

    private static ToolStripMenuItem Check(string text, bool initial, Action<bool> onToggle)
    {
        var item = new ToolStripMenuItem(text) { CheckOnClick = true, Checked = initial };
        item.CheckedChanged += (_, _) => onToggle(item.Checked);
        return item;
    }

    private Icon IconFor(AppState state)
    {
        if (_icons.TryGetValue(state, out var cached))
        {
            return cached;
        }

        var color = ColorTranslator.FromHtml(AppStateInfo.Color(state));
        var icon = CreateDotIcon(color);
        _icons[state] = icon;
        return icon;
    }

    private static Icon CreateDotIcon(Color dotColor)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var face = new SolidBrush(Color.FromArgb(255, 20, 23, 28));
            g.FillEllipse(face, 1, 1, 30, 30);
            using var ring = new Pen(Color.FromArgb(255, 35, 39, 46), 2f);
            g.DrawEllipse(ring, 2, 2, 28, 28);
            using var dot = new SolidBrush(dotColor);
            g.FillEllipse(dot, 9, 9, 14, 14);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var icon in _icons.Values)
        {
            icon.Dispose();
        }

        _icons.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
