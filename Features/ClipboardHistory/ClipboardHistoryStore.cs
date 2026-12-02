using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kutu.Features.ClipboardHistory;

internal sealed record ClipboardEntry(Guid Id, string Text, DateTimeOffset CreatedUtc);

internal sealed class ClipboardHistoryStore
{
    internal const int MaxEntries = 1000;
    internal const int MaxTextLength = 1_000_000;
    internal const int MaxTotalTextLength = 8_000_000;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly string _path;
    private readonly int _totalTextLimit;
    private readonly object _writeLock = new();
    private List<ClipboardEntry> _entries = [];
    private ClipboardHistoryData? _pendingSave;
    private Task _writerTask = Task.CompletedTask;
    private bool _writerRunning;
    private Exception? _saveError;

    internal bool Enabled { get; private set; }
    internal int Count => _entries.Count;
    internal event Action<Exception>? SaveFailed;

    internal ClipboardHistoryStore(string path, int totalTextLimit = MaxTotalTextLength)
    {
        if (totalTextLimit < 1 || totalTextLimit > MaxTotalTextLength)
            throw new ArgumentOutOfRangeException(nameof(totalTextLimit));
        _path = path;
        _totalTextLimit = totalTextLimit;
        if (!File.Exists(path)) return;
        ClipboardHistoryData? data;
        try
        {
            using var stream = File.OpenRead(path);
            data = JsonSerializer.Deserialize<ClipboardHistoryData>(stream);
        }
        catch (JsonException) { return; }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        if (data is null) return;
        Enabled = data.Enabled;
        var totalLength = 0;
        foreach (var entry in (data.Entries ?? []).OrderByDescending(entry => entry.CreatedUtc))
        {
            if (string.IsNullOrWhiteSpace(entry.Text) || entry.CreatedUtc < DateTimeOffset.UtcNow - Retention ||
                entry.Text.Length > MaxTextLength) continue;
            if (_entries.Count == MaxEntries || totalLength + entry.Text.Length > _totalTextLimit) break;
            _entries.Add(entry);
            totalLength += entry.Text.Length;
        }
    }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        QueueSave();
    }

    internal bool Record(string? text, DateTimeOffset? now = null)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength ||
            text.Length > _totalTextLimit) return false;
        var time = now ?? DateTimeOffset.UtcNow;
        if (_entries.FirstOrDefault()?.Text == text) return false;
        var next = new List<ClipboardEntry>(Math.Min(MaxEntries, _entries.Count + 1))
        {
            new(Guid.NewGuid(), text, time)
        };
        var totalLength = text.Length;
        foreach (var entry in _entries)
        {
            if (entry.CreatedUtc < time - Retention || entry.Text == text) continue;
            if (next.Count == MaxEntries || totalLength + entry.Text.Length > _totalTextLimit) break;
            next.Add(entry);
            totalLength += entry.Text.Length;
        }
        _entries = next;
        QueueSave();
        return true;
    }

    internal IReadOnlyList<ClipboardEntry> Search(string? query, int take = 100)
    {
        var term = query?.Trim();
        return _entries.Where(entry => string.IsNullOrEmpty(term) ||
            entry.Text.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(take).ToArray();
    }

    internal void Clear()
    {
        _entries = [];
        QueueSave();
    }

    internal bool Remove(Guid id)
    {
        var index = _entries.FindIndex(entry => entry.Id == id);
        if (index < 0) return false;
        _entries.RemoveAt(index);
        QueueSave();
        return true;
    }

    internal async Task FlushAsync()
    {
        Task writer;
        lock (_writeLock) writer = _writerTask;
        await writer.ConfigureAwait(false);
        lock (_writeLock)
        {
            if (_saveError is not null) throw new IOException("剪贴历史保存失败。", _saveError);
        }
    }

    private void QueueSave()
    {
        var snapshot = new ClipboardHistoryData(Enabled, [.. _entries]);
        lock (_writeLock)
        {
            _pendingSave = snapshot;
            _saveError = null;
            if (_writerRunning) return;
            _writerRunning = true;
            _writerTask = Task.Run(WriteLoopAsync);
        }
    }

    private async Task WriteLoopAsync()
    {
        while (true)
        {
            await Task.Delay(250).ConfigureAwait(false);
            ClipboardHistoryData snapshot;
            lock (_writeLock)
            {
                snapshot = _pendingSave!;
                _pendingSave = null;
            }
            try { Save(snapshot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lock (_writeLock)
                {
                    _saveError = ex;
                    _writerRunning = false;
                }
                SaveFailed?.Invoke(ex);
                return;
            }
            lock (_writeLock)
            {
                if (_pendingSave is not null) continue;
                _writerRunning = false;
                return;
            }
        }
    }

    private void Save(ClipboardHistoryData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, System.IO.FileShare.None,
                       bufferSize: 64 * 1024)) JsonSerializer.Serialize(stream, data, StorageJsonOptions);
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private sealed record ClipboardHistoryData(bool Enabled, List<ClipboardEntry> Entries);
}
