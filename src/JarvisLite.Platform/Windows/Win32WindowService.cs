using System.Diagnostics;
using System.Text;
using JarvisLite.Core;
using JarvisLite.Core.Abstractions;

namespace JarvisLite.Platform.Windows;

/// <summary>
/// Enumerates top-level windows via Win32, classifies them with <see cref="WindowClassifier"/>,
/// focuses them (with the foreground-lock workaround), and tracks windows we launched.
/// </summary>
public sealed class Win32WindowService : IClaudeWindowService
{
    private readonly Dictionary<string, long> _launched = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private WindowClassifier _classifier;

    public Win32WindowService(ProjectRegistry registry) => _classifier = new WindowClassifier(registry);

    /// <summary>Swap in a freshly loaded registry (after a config reload) for title-based matching.</summary>
    public void UpdateRegistry(ProjectRegistry registry) => _classifier = new WindowClassifier(registry);

    public long? LastActiveClaude { get; private set; }

    public IReadOnlyList<ClaudeWindow> Discover() => _classifier.Classify(EnumerateTopLevelWindows());

    /// <summary>All visible, titled top-level windows. Used by discovery and the launcher's new-window diff.</summary>
    public IReadOnlyList<WindowInfo> EnumerateTopLevelWindows()
    {
        var windows = new List<WindowInfo>();
        var processCache = new Dictionary<uint, (string Name, string? Path)>();

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
            {
                return true;
            }

            var length = NativeMethods.GetWindowTextLength(hWnd);
            if (length == 0)
            {
                return true;
            }

            var titleBuilder = new StringBuilder(length + 1);
            NativeMethods.GetWindowText(hWnd, titleBuilder, titleBuilder.Capacity);

            var classBuilder = new StringBuilder(256);
            NativeMethods.GetClassName(hWnd, classBuilder, classBuilder.Capacity);

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (!processCache.TryGetValue(pid, out var proc))
            {
                proc = ResolveProcess(pid);
                processCache[pid] = proc;
            }

            windows.Add(new WindowInfo(
                Handle: hWnd.ToInt64(),
                Title: titleBuilder.ToString(),
                ClassName: classBuilder.ToString(),
                ProcessId: (int)pid,
                ProcessName: proc.Name,
                ProcessPath: proc.Path,
                IsVisible: true));

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    private static (string Name, string? Path) ResolveProcess(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            string? path = null;
            try
            {
                path = process.MainModule?.FileName;
            }
            catch
            {
                // MainModule throws for protected / cross-bitness processes; the name alone is enough.
            }

            return (process.ProcessName, path);
        }
        catch
        {
            return ("", null);
        }
    }

    public WindowInfo? GetForegroundWindow()
    {
        var hWnd = NativeMethods.GetForegroundWindow();
        if (hWnd == IntPtr.Zero)
        {
            return null;
        }

        var handle = hWnd.ToInt64();
        return EnumerateTopLevelWindows().FirstOrDefault(w => w.Handle == handle);
    }

    public bool Focus(long handle)
    {
        var hWnd = new IntPtr(handle);
        if (hWnd == IntPtr.Zero)
        {
            return false;
        }

        if (NativeMethods.IsIconic(hWnd))
        {
            NativeMethods.ShowWindow(hWnd, NativeMethods.SW_RESTORE);
        }

        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();

        var attached = false;
        if (foregroundThread != currentThread && foreground != IntPtr.Zero)
        {
            attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        }

        NativeMethods.BringWindowToTop(hWnd);
        var ok = NativeMethods.SetForegroundWindow(hWnd);

        if (attached)
        {
            NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }

        if (ok)
        {
            RememberActiveClaude(handle);
        }

        return ok;
    }

    public void RegisterLaunched(string projectKey, long handle)
    {
        lock (_gate)
        {
            _launched[projectKey] = handle;
        }

        RememberActiveClaude(handle);
    }

    public long? GetLaunched(string projectKey)
    {
        lock (_gate)
        {
            return _launched.TryGetValue(projectKey, out var handle) ? handle : null;
        }
    }

    public void RememberActiveClaude(long handle) => LastActiveClaude = handle;
}
