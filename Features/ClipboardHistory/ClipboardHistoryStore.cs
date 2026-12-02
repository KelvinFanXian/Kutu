using System.IO;
using System.Text.Json;

namespace Kutu.Features.ClipboardHistory;

internal sealed record ClipboardEntry(Guid Id, string Text, DateTimeOffset CreatedUtc);

internal sealed class ClipboardHistoryStore
{
    internal const int MaxEntries = 1000;
    internal const int MaxTextLength = 20_000;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private readonly string _path;
    private List<ClipboardEntry> _entries = [];

    internal bool Enabled { get; private set; }
    internal int Count => _entries.Count;

    internal ClipboardHistoryStore(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        ClipboardHistoryData? data;
        try { data = JsonSerializer.Deserialize<ClipboardHistoryData>(File.ReadAllText(path)); }
        catch (JsonException) { return; }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        if (data is null) return;
        Enabled = data.Enabled;
        _entries = (data.Entries ?? [])
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Text) && entry.CreatedUtc >= DateTimeOffset.UtcNow - Retention)
            .OrderByDescending(entry => entry.CreatedUtc)
            .Take(MaxEntries)
            .ToList();
    }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Save(enabled, _entries);
        Enabled = enabled;
    }

    internal bool Record(string? text, DateTimeOffset? now = null)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength) return false;
        var time = now ?? DateTimeOffset.UtcNow;
        if (_entries.FirstOrDefault()?.Text == text) return false;
        var next = _entries.Where(entry => entry.Text != text && entry.CreatedUtc >= time - Retention)
            .Prepend(new ClipboardEntry(Guid.NewGuid(), text, time))
            .Take(MaxEntries)
            .ToList();
        Save(Enabled, next);
        _entries = next;
        return true;
    }

    internal IReadOnlyList<ClipboardEntry> Search(string? query, int take = 100) =>
        _entries.Where(entry => string.IsNullOrWhiteSpace(query) ||
            entry.Text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(take)
            .ToArray();

    internal void Clear()
    {
        Save(Enabled, []);
        _entries = [];
    }

    private void Save(bool enabled, List<ClipboardEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new ClipboardHistoryData(enabled, entries)));
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private sealed record ClipboardHistoryData(bool Enabled, List<ClipboardEntry> Entries);
}
