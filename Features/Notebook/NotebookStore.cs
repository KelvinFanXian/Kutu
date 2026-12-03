using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Kutu.Features.Notebook;

internal sealed record NotebookWeather(string City, string Condition, int LowCelsius, int HighCelsius,
    DateTimeOffset ObservedUtc, string Source = "Open-Meteo");

internal sealed record NotebookPage(Guid Id, string Body, DateTimeOffset CreatedUtc,
    NotebookWeather? Weather = null)
{
    internal static NotebookPage Blank() => new(Guid.NewGuid(), "", DateTimeOffset.UtcNow);
}

internal sealed record NotebookData(List<NotebookPage> Pages, int SelectedIndex, string? LastCity);

internal sealed class NotebookStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly string _path;
    private readonly object _writeLock = new();
    private List<NotebookPage> _pages = [NotebookPage.Blank()];
    private NotebookData? _pendingSave;
    private Task _writerTask = Task.CompletedTask;
    private bool _writerRunning;
    private Exception? _saveError;

    internal IReadOnlyList<NotebookPage> Pages => _pages;
    internal int SelectedIndex { get; private set; }
    internal NotebookPage CurrentPage => _pages[SelectedIndex];
    internal string? LastCity { get; private set; }
    internal string? LoadWarning { get; }
    internal event Action<Exception>? SaveFailed;
    internal event Action? Saved;

    internal NotebookStore(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        try
        {
            using var stream = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<NotebookData>(stream);
            if (data?.Pages is not { Count: > 0 } ||
                data.Pages.Any(page => page.Id == Guid.Empty || page.Body is null))
                throw new JsonException("笔记数据不完整。");
            _pages = data.Pages;
            SelectedIndex = Math.Clamp(data.SelectedIndex, 0, _pages.Count - 1);
            LastCity = data.LastCity;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var recovery = Path.Combine(Path.GetDirectoryName(path)!,
                $"pages-recovery-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.json");
            try { File.Copy(path, recovery, overwrite: false); }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException) { }
            LoadWarning = "笔记文件读取失败，原文件已保留为恢复副本。";
        }
    }

    internal void UpdateBody(string body)
    {
        if (CurrentPage.Body == body) return;
        _pages[SelectedIndex] = CurrentPage with { Body = body };
        QueueSave();
    }

    internal void UpdateWeather(Guid pageId, NotebookWeather weather)
    {
        var index = _pages.FindIndex(page => page.Id == pageId);
        if (index < 0) return;
        _pages[index] = _pages[index] with { Weather = weather };
        QueueSave();
    }

    internal void RememberCity(string city)
    {
        LastCity = city;
        QueueSave();
    }

    internal void AddPage()
    {
        _pages.Add(NotebookPage.Blank());
        SelectedIndex = _pages.Count - 1;
        QueueSave();
    }

    internal void DeleteCurrentPage()
    {
        if (_pages.Count == 1) _pages[0] = NotebookPage.Blank();
        else
        {
            _pages.RemoveAt(SelectedIndex);
            SelectedIndex = Math.Min(SelectedIndex, _pages.Count - 1);
        }
        QueueSave();
    }

    internal bool SelectPage(int index)
    {
        if (index < 0 || index >= _pages.Count || index == SelectedIndex) return false;
        SelectedIndex = index;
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
            if (_saveError is not null) throw new IOException("笔记保存失败。", _saveError);
        }
    }

    private void QueueSave()
    {
        var snapshot = new NotebookData([.. _pages], SelectedIndex, LastCity);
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
            await Task.Delay(350).ConfigureAwait(false);
            NotebookData snapshot;
            lock (_writeLock)
            {
                snapshot = _pendingSave!;
                _pendingSave = null;
            }
            try
            {
                Save(snapshot);
            }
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
            var complete = false;
            lock (_writeLock)
            {
                if (_pendingSave is not null) continue;
                _writerRunning = false;
                complete = true;
            }
            if (complete) Saved?.Invoke();
            return;
        }
    }

    private void Save(NotebookData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                       System.IO.FileShare.None, bufferSize: 64 * 1024)) JsonSerializer.Serialize(stream, data, JsonOptions);
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
