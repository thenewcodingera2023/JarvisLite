using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JarvisLite.App.Logging;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

public sealed record LogEntry(DateTime Timestamp, LogLevel Level, string Category, string Message);

/// <summary>
/// Tiny thread-safe logger: appends to a daily file and keeps an in-memory ring buffer the panel
/// subscribes to. No external logging dependency. Dictated text is redacted unless full logging is on.
/// </summary>
public sealed class AppLogger
{
    private const int RingCapacity = 400;

    private readonly object _gate = new();
    private readonly LinkedList<LogEntry> _ring = new();
    private readonly string _filePath;

    public AppLogger(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        _filePath = Path.Combine(logDirectory, $"jarvislite-{DateTime.Now:yyyyMMdd}.log");
    }

    public bool DebugEnabled { get; set; }

    public string FilePath => _filePath;

    public event EventHandler<LogEntry>? Logged;

    public void Debug(string category, string message)
    {
        if (DebugEnabled)
        {
            Write(LogLevel.Debug, category, message);
        }
    }

    public void Info(string category, string message) => Write(LogLevel.Info, category, message);

    public void Warn(string category, string message) => Write(LogLevel.Warn, category, message);

    public void Error(string category, string message) => Write(LogLevel.Error, category, message);

    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_gate)
        {
            return _ring.ToList();
        }
    }

    /// <summary>Redact dictated text unless full transcript logging is explicitly enabled.</summary>
    public static string Redact(string? text, bool full) =>
        full ? text ?? "" : $"[{(text ?? string.Empty).Length} chars hidden]";

    private void Write(LogLevel level, string category, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, category, message);

        lock (_gate)
        {
            _ring.AddLast(entry);
            while (_ring.Count > RingCapacity)
            {
                _ring.RemoveFirst();
            }

            try
            {
                File.AppendAllText(_filePath,
                    $"{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{level,-5}] {category}: {message}{Environment.NewLine}");
            }
            catch
            {
                // Logging must never throw into the app.
            }
        }

        Logged?.Invoke(this, entry);
    }
}
