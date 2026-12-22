using System.Collections.Concurrent;
using System.Text;

namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public sealed class ActivityLogService
{
    private const int MaxEntries = 1000;
    private readonly ConcurrentQueue<ActivityLogEntry> _entries = new();
    private readonly object _fileLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly string? _logDirectory;

    public ActivityLogService(TimeProvider? timeProvider = null, string? logDirectory = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logDirectory = logDirectory;
    }

    public event EventHandler<ActivityLogEntry>? EntryAdded;

    public IReadOnlyList<ActivityLogEntry> Recent => _entries.ToArray();

    public void Add(string category, string message, bool success = true, string? clientIp = null)
    {
        var entry = new ActivityLogEntry
        {
            Timestamp = _timeProvider.GetLocalNow(),
            Category = category,
            Message = message,
            ClientIp = clientIp,
            Success = success
        };

        _entries.Enqueue(entry);
        while (_entries.Count > MaxEntries && _entries.TryDequeue(out _))
        {
        }

        TryWriteFile(entry);
        EntryAdded?.Invoke(this, entry);
    }

    public void Clear()
    {
        while (_entries.TryDequeue(out _))
        {
        }
    }

    private void TryWriteFile(ActivityLogEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_logDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_logDirectory);
            var path = Path.Combine(_logDirectory, $"app-{DateTime.Now:yyyyMMdd}.log");
            var line = new StringBuilder()
                .Append(entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"))
                .Append('\t')
                .Append(entry.Category)
                .Append('\t')
                .Append(entry.ClientIp ?? "-")
                .Append('\t')
                .Append(entry.Success ? "OK" : "FAIL")
                .Append('\t')
                .Append(entry.Message.Replace('\r', ' ').Replace('\n', ' '))
                .AppendLine()
                .ToString();

            lock (_fileLock)
            {
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // Logging must never break a request.
        }
    }
}
