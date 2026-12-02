using System.IO;
using System.Text.Json;

namespace Kutu.Features.SharedSnippets;

internal sealed record SharedSnippet(Guid Id, string Title, string Body, string DeviceId,
    string SourceIp, DateTimeOffset CreatedUtc);

internal sealed record SharedSnippetPage(IReadOnlyList<SharedSnippet> Items, int Total, int Page, int PageSize);

internal sealed class SharedSnippetStore
{
    internal const int MaxItems = 1000;
    internal const int MaxTitleLength = 120;
    internal const int MaxBodyLength = 10_000;
    private readonly string _path;
    private readonly int _capacity;
    private readonly object _gate = new();
    private List<SharedSnippet> _items;

    internal SharedSnippetStore(string path, int capacity = MaxItems)
    {
        if (capacity < 1 || capacity > MaxItems) throw new ArgumentOutOfRangeException(nameof(capacity));
        _path = path;
        _capacity = capacity;
        _items = File.Exists(path)
            ? JsonSerializer.Deserialize<List<SharedSnippet>>(File.ReadAllText(path))
                ?? throw new InvalidDataException("共享词条数据文件无效。")
            : [];
        _items = _items.OrderByDescending(item => item.CreatedUtc).Take(_capacity).ToList();
    }

    internal SharedSnippet Add(string? title, string? body, string deviceId, string sourceIp)
    {
        title = title?.Trim();
        body = body?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength ||
            string.IsNullOrWhiteSpace(body) || body.Length > MaxBodyLength)
            throw new ArgumentException("标题或内容为空，或超过长度上限。");
        if (deviceId.Length != 32 || !deviceId.All(Uri.IsHexDigit))
            throw new ArgumentException("设备 ID 无效。");
        var item = new SharedSnippet(Guid.NewGuid(), title, body, deviceId.ToLowerInvariant(),
            sourceIp, DateTimeOffset.UtcNow);
        lock (_gate)
        {
            var next = _items.Prepend(item).Take(_capacity).ToList();
            Save(next);
            _items = next;
        }
        return item;
    }

    internal SharedSnippetPage Search(string? query, int page, int pageSize = 20)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 50);
        lock (_gate)
        {
            var matching = string.IsNullOrWhiteSpace(query) ? _items :
                _items.Where(item => item.Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    item.Body.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    item.DeviceId.StartsWith(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            return new SharedSnippetPage(matching.Skip((page - 1) * pageSize).Take(pageSize).ToArray(),
                matching.Count, page, pageSize);
        }
    }

    private void Save(List<SharedSnippet> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(items));
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
