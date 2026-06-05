using System.Diagnostics;
using System.IO;
using JarvisLite.Core;
using JarvisLite.Core.Abstractions;

namespace JarvisLite.Platform.Windows;

/// <summary>
/// Opens Claude Code in a project folder (Windows Terminal preferred, PowerShell fallback) and
/// focuses/opens Claude Desktop. Only the configured command is ever executed — never dictated text.
/// Launched terminals are titled with a "[jarvislite:&lt;key&gt;]" tag and their window handle is captured
/// by a before/after window diff so they can be reliably re-focused later.
/// </summary>
public sealed class ClaudeLauncher : IClaudeLauncher
{
    private readonly Win32WindowService _windows;
    private readonly object _launchGate = new();
    private string? _desktopAumid;
    private bool _desktopAumidResolved;

    public ClaudeLauncher(Win32WindowService windows) => _windows = windows;

    public LaunchResult OpenClaudeCode(ProjectEntry project)
    {
        if (string.IsNullOrWhiteSpace(project.Folder) || !Directory.Exists(project.Folder))
        {
            return new LaunchResult(false, $"Project folder not found: \"{project.Folder}\".");
        }

        var claude = ResolveClaudeExecutable(project.DefaultCommand);
        if (claude is null)
        {
            return new LaunchResult(false,
                $"Could not resolve the \"{project.DefaultCommand}\" command. " +
                "Set an absolute path in projects.json (defaultCommand) or ensure Claude Code is installed.");
        }

        var title = $"Claude Code — {project.DisplayName} [jarvislite:{project.Key}]";

        // Serialize launches so two concurrent OpenClaudeCode calls can't cross-claim each other's
        // new window via the before/after diff.
        long? handle;
        lock (_launchGate)
        {
            var before = TerminalHandles();

            var started = TryLaunchWindowsTerminal(project.Folder, claude, title)
                          || TryLaunchConsole(project.Folder, claude, title);

            if (!started)
            {
                return new LaunchResult(false, "Could not start a terminal for Claude Code.");
            }

            handle = WaitForNewTerminal(before, project.Key, TimeSpan.FromSeconds(3));
        }

        if (handle is not null)
        {
            _windows.RegisterLaunched(project.Key, handle.Value);
        }

        return new LaunchResult(true,
            $"Opened Claude Code in {project.DisplayName} ({project.Folder}).", handle);
    }

    public LaunchResult OpenClaudeDesktop()
    {
        var desktop = _windows.Discover().FirstOrDefault(w => w.Kind == ClaudeWindowKind.Desktop);
        if (desktop is not null)
        {
            var focused = _windows.Focus(desktop.Window.Handle);
            return new LaunchResult(focused,
                focused ? "Focused the running Claude Desktop window."
                        : "Found Claude Desktop but could not bring it to the foreground.",
                desktop.Window.Handle);
        }

        if (TryLaunchDesktopViaShell())
        {
            return new LaunchResult(true, "Launched Claude Desktop.");
        }

        return new LaunchResult(false,
            "Claude Desktop is not running and could not be launched automatically. Open it from the Start menu.");
    }

    public string? ResolveClaudeExecutable(string configuredCommand)
    {
        var command = string.IsNullOrWhiteSpace(configuredCommand) ? "claude" : configuredCommand.Trim();

        // 1) An absolute path the user configured.
        if (Path.IsPathRooted(command) && File.Exists(command))
        {
            return command;
        }

        // 2) On PATH (claude.cmd / claude.exe / claude).
        var onPath = FindOnPath(command) ?? FindOnPath("claude");
        if (onPath is not null)
        {
            return onPath;
        }

        // 3) The native installer's versioned exe: %APPDATA%\Claude\claude-code\<version>\claude.exe (newest).
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude-code");
        if (Directory.Exists(root))
        {
            // Order by parsed SemVer-ish version, not lexicographically (so 1.0.10 beats 1.0.9).
            var newest = Directory.GetDirectories(root)
                .Where(dir => File.Exists(Path.Combine(dir, "claude.exe")))
                .OrderByDescending(dir => ParseVersion(Path.GetFileName(dir)))
                .ThenByDescending(dir => dir, StringComparer.OrdinalIgnoreCase)
                .Select(dir => Path.Combine(dir, "claude.exe"))
                .FirstOrDefault();
            if (newest is not null)
            {
                return newest;
            }
        }

        return null;
    }

    private bool TryLaunchWindowsTerminal(string folder, string claude, string title)
    {
        var wt = FindOnPath("wt") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "wt.exe");
        if (!File.Exists(wt))
        {
            return false;
        }

        var shell = FindOnPath("pwsh") is not null ? "pwsh" : "powershell";
        var script = $"$Host.UI.RawUI.WindowTitle = '{Escape(title)}'; & '{Escape(claude)}'";

        var psi = new ProcessStartInfo
        {
            FileName = wt,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-w");
        psi.ArgumentList.Add("new");
        psi.ArgumentList.Add("new-tab");
        psi.ArgumentList.Add("--title");
        psi.ArgumentList.Add(title);
        psi.ArgumentList.Add("--startingDirectory");
        psi.ArgumentList.Add(folder);
        psi.ArgumentList.Add(shell);
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);

        return TryStart(psi);
    }

    private bool TryLaunchConsole(string folder, string claude, string title)
    {
        var shell = FindOnPath("pwsh") ?? FindOnPath("powershell") ?? "powershell.exe";
        var script =
            $"$Host.UI.RawUI.WindowTitle = '{Escape(title)}'; " +
            $"Set-Location -LiteralPath '{Escape(folder)}'; & '{Escape(claude)}'";

        var psi = new ProcessStartInfo
        {
            FileName = shell,
            UseShellExecute = true, // gives the console its own window
            WorkingDirectory = folder,
        };
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);

        return TryStart(psi);
    }

    private bool TryLaunchDesktopViaShell()
    {
        var aumid = ResolveDesktopAumid();
        if (aumid is null)
        {
            return false;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"shell:AppsFolder\\{aumid}",
            UseShellExecute = true,
        });
    }

    private string? ResolveDesktopAumid()
    {
        if (_desktopAumidResolved)
        {
            return _desktopAumid;
        }

        _desktopAumidResolved = true;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -Command " +
                            "\"(Get-StartApps | Where-Object { $_.Name -like 'Claude*' } | Select-Object -First 1).AppID\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            // Read async + bound the wait, then kill if it overran, so a hung powershell can't block
            // the caller indefinitely (ReadToEnd-before-WaitForExit would defeat the timeout).
            var readTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(4000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // ignore
                }
            }

            var output = (readTask.Wait(500) ? readTask.Result : string.Empty).Trim();
            _desktopAumid = string.IsNullOrWhiteSpace(output) ? null : output;
        }
        catch
        {
            _desktopAumid = null;
        }

        return _desktopAumid;
    }

    private HashSet<long> TerminalHandles() =>
        _windows.EnumerateTopLevelWindows()
            .Where(IsTerminal)
            .Select(w => w.Handle)
            .ToHashSet();

    private long? WaitForNewTerminal(HashSet<long> before, string projectKey, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var tag = $"[jarvislite:{projectKey}]";

        while (DateTime.UtcNow < deadline)
        {
            // Best (and authoritative): a brand-new terminal carrying our tag.
            var tagged = _windows.EnumerateTopLevelWindows().FirstOrDefault(w =>
                IsTerminal(w) &&
                !before.Contains(w.Handle) &&
                w.Title.Contains(tag, StringComparison.OrdinalIgnoreCase));
            if (tagged is not null)
            {
                return tagged.Handle;
            }

            Thread.Sleep(150);
        }

        // The tag never appeared (a shell may have rewritten the title). Only fall back to an untagged
        // new terminal when there is EXACTLY ONE, so a coincidental terminal opened during the wait —
        // or a concurrent launch — can't be mis-registered to this project.
        var fresh = _windows.EnumerateTopLevelWindows()
            .Where(w => IsTerminal(w) && !before.Contains(w.Handle))
            .ToList();
        return fresh.Count == 1 ? fresh[0].Handle : null;
    }

    private static bool IsTerminal(WindowInfo w)
    {
        var name = w.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? w.ProcessName[..^4]
            : w.ProcessName;
        return name is "WindowsTerminal" or "powershell" or "pwsh" or "cmd" or "conhost" or "OpenConsole";
    }

    private static bool TryStart(ProcessStartInfo psi)
    {
        try
        {
            return Process.Start(psi) is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindOnPath(string command)
    {
        var hasExtension = Path.HasExtension(command);
        var candidates = hasExtension
            ? new[] { command }
            : new[] { command + ".exe", command + ".cmd", command + ".bat", command };

        var pathDirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        foreach (var dir in pathDirs)
        {
            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.Combine(dir, candidate);
                    if (File.Exists(full))
                    {
                        return full;
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return null;
    }

    private static string Escape(string value) => value.Replace("'", "''");

    private static Version ParseVersion(string? leaf) =>
        Version.TryParse(leaf, out var version) ? version : new Version(0, 0);
}
