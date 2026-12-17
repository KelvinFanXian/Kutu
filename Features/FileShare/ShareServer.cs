using System.IO;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Kutu.Features.FileShare;

internal sealed class ShareServer : IDisposable
{
    public const int DefaultPort = 1234;
    public const long MaxUploadBytes = 10L * 1024 * 1024 * 1024;
    private readonly string _root;
    private readonly string _shareScope;
    private readonly string _uploadToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly ResumableUploadStore _resumableUploads = new();
    private readonly SemaphoreSlim _checksumGate = new(1, 1);
    private readonly bool _loopbackOnly;
    private WebApplication? _app;

    public int Port { get; }

    public ShareServer(string root, int port = DefaultPort, bool loopbackOnly = false)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _shareScope = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_root.ToUpperInvariant())));
        Port = port;
        _loopbackOnly = loopbackOnly;
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.ConfigureKestrel(options =>
        {
            if (_loopbackOnly) options.ListenLocalhost(Port);
            else options.Listen(IPAddress.Any, Port);
            options.Limits.MaxRequestBodySize = MaxUploadBytes;
        });
        var app = builder.Build();
        app.MapMethods("/", ["GET", "HEAD"], HandleRequestAsync);
        app.MapMethods("/{**relativePath}", ["GET", "HEAD"], HandleRequestAsync);
        app.MapMethods("/favicon.ico", ["GET", "HEAD"], context => SendBrandAssetAsync(context, "Kutu.Brand.Favicon", "image/x-icon"));
        app.MapMethods("/_kutu/preview", ["GET", "HEAD"], HandlePreviewAsync);
        app.MapGet("/_kutu/checksum", HandleChecksumAsync);
        app.MapPost("/_kutu/upload", HandleUploadAsync);
        app.MapPost("/_kutu/upload/session", HandleUploadSessionAsync);
        app.MapPost("/_kutu/upload/verify", HandleUploadVerifyAsync);
        app.MapPost("/_kutu/upload/chunk", HandleUploadChunkAsync);
        app.MapPost("/_kutu/upload/diagnostic", HandleUploadDiagnosticAsync);
        app.MapPost("/_kutu/upload/finish", HandleUploadFinishAsync);
        app.MapPost("/_kutu/upload/cancel", HandleUploadCancelAsync);
        try
        {
            await app.StartAsync();
            _app = app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public async Task StopAsync()
    {
        if (_app is null) return;
        var app = _app;
        _app = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await app.StopAsync(timeout.Token).ConfigureAwait(false); }
        finally { await app.DisposeAsync().ConfigureAwait(false); }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private async Task HandleRequestAsync(HttpContext context)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";

        var relative = context.Request.RouteValues["relativePath"]?.ToString() ?? "";
        try
        {
            var (fullPath, segments, error) = ResolvePath(relative);
            if (error != 0) { context.Response.StatusCode = error; return; }

            if (Directory.Exists(fullPath!))
            {
                await SendDirectoryAsync(context, fullPath!, segments);
                return;
            }
            if (File.Exists(fullPath!))
            {
                await Results.File(fullPath!, "application/octet-stream", Path.GetFileName(fullPath),
                    enableRangeProcessing: true).ExecuteAsync(context);
                return;
            }
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }
        catch (FileNotFoundException) { context.Response.StatusCode = StatusCodes.Status404NotFound; }
        catch (DirectoryNotFoundException) { context.Response.StatusCode = StatusCodes.Status404NotFound; }
        catch (UnauthorizedAccessException) { context.Response.StatusCode = StatusCodes.Status403Forbidden; }
        catch (IOException) { context.Response.StatusCode = StatusCodes.Status500InternalServerError; }
        catch (ArgumentException) { context.Response.StatusCode = StatusCodes.Status400BadRequest; }
    }

    private async Task HandleUploadAsync(HttpContext context)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "no-store";
        if (context.Request.Headers["X-Kutu-Upload-Token"] != _uploadToken)
        {
            await ErrorAsync(context, StatusCodes.Status403Forbidden, "请从 Kutu 分享页面选择文件上传。");
            return;
        }

        var name = context.Request.Query["name"].ToString();
        if (!ValidFileName(name))
        {
            await ErrorAsync(context, StatusCodes.Status400BadRequest, "文件名无效。");
            return;
        }
        if (context.Request.ContentLength is > MaxUploadBytes)
        {
            await ErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "文件超过 10 GB 上限。");
            return;
        }

        string? temporary = null;
        try
        {
            var (directory, _, error) = ResolvePath(context.Request.Query["path"].ToString());
            if (error != 0) { await ErrorAsync(context, error, "目标文件夹不可访问。"); return; }
            if (!Directory.Exists(directory!))
            {
                await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。");
                return;
            }
            var destination = Path.Combine(directory!, name);
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                await ErrorAsync(context, StatusCodes.Status409Conflict, "同名文件已存在，请先在本机处理或更改文件名。");
                return;
            }

            temporary = Path.Combine(directory!, $".kutu-upload-{Guid.NewGuid():N}.tmp");
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                System.IO.FileShare.None, 64 * 1024, FileOptions.Asynchronous))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                int count;
                while ((count = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                {
                    total += count;
                    if (total > MaxUploadBytes)
                    {
                        await ErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "文件超过 10 GB 上限。");
                        return;
                    }
                    await output.WriteAsync(buffer.AsMemory(0, count), context.RequestAborted);
                }
            }
            File.Move(temporary, destination, overwrite: false);
            temporary = null;
            context.Response.StatusCode = StatusCodes.Status201Created;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("上传完成。");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (FileNotFoundException) { await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。"); }
        catch (DirectoryNotFoundException) { await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。"); }
        catch (UnauthorizedAccessException) { await ErrorAsync(context, StatusCodes.Status403Forbidden, "没有写入权限。"); }
        catch (IOException)
        {
            await ErrorAsync(context, StatusCodes.Status409Conflict, "上传失败：文件已存在或磁盘不可写。");
        }
        catch (ArgumentException) { await ErrorAsync(context, StatusCodes.Status400BadRequest, "目标路径无效。"); }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); } catch (IOException) { }
            }
        }
    }

    private async Task HandleUploadSessionAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        var name = context.Request.Query["name"].ToString();
        if (!ValidFileName(name) || !long.TryParse(context.Request.Query["size"], out var size) ||
            !long.TryParse(context.Request.Query["modified"], out var modified))
        {
            await ErrorAsync(context, StatusCodes.Status400BadRequest, "文件信息无效。");
            return;
        }
        var id = context.Request.Query["id"].ToString();
        try
        {
            var state = await _resumableUploads.StartAsync(directory, name, size, modified,
                id.Length == 0 ? null : id, context.RequestAborted);
            await context.Response.WriteAsJsonAsync(new
            {
                state.Id, state.Offset, state.Complete,
                PreferCompatible = state.LastFailure is { Stage: "request", Expected: <= 16 * 1024 }
            });
        }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task HandleUploadVerifyAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        if (!long.TryParse(context.Request.Query["offset"], out var offset) ||
            context.Request.ContentLength is not (>= 1 and <= 16 * 1024))
        {
            await ErrorAsync(context, 400, "续传校验参数无效。");
            return;
        }
        try
        {
            var sample = new byte[(int)context.Request.ContentLength.Value];
            await context.Request.Body.ReadExactlyAsync(sample, context.RequestAborted);
            await _resumableUploads.VerifyResumeSampleAsync(directory, context.Request.Query["id"].ToString(),
                offset, sample, context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }
        catch (EndOfStreamException) { await ErrorAsync(context, 408, "文件校验连接中断，正在重试。"); }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task HandleUploadChunkAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        if (!long.TryParse(context.Request.Query["offset"], out var offset) ||
            context.Request.ContentLength is not long length)
        {
            await ErrorAsync(context, StatusCodes.Status400BadRequest, "上传分块信息无效。");
            return;
        }
        var id = context.Request.Query["id"].ToString();
        try
        {
            UploadState state;
            if (context.Request.Query["encoding"] == "base64")
            {
                // Keep the text transfer option bounded to 256 KiB of original data.
                const int maxEncodedLength = (256 * 1024 + 2) / 3 * 4;
                if (length is <= 0 or > maxEncodedLength)
                    throw new UploadProblem(413, "兼容上传分块过大。");
                var encoded = new byte[(int)length];
                var received = 0;
                try
                {
                    while (received < encoded.Length)
                    {
                        var count = await context.Request.Body.ReadAsync(encoded.AsMemory(received), context.RequestAborted);
                        if (count == 0) throw new EndOfStreamException();
                        received += count;
                    }
                }
                catch (Exception error) when (error is IOException or OperationCanceledException)
                {
                    var failure = new UploadFailure(DateTime.UtcNow, "compatible-request", received, length,
                        error.GetType().Name);
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try { await _resumableUploads.RecordFailureAsync(directory, id, offset, failure, false, timeout.Token); }
                    catch (Exception saveError) when (saveError is IOException or OperationCanceledException or UploadProblem or UnauthorizedAccessException) { }
                    throw new UploadProblem(503, "兼容上传分块未完整到达，正在重试。");
                }
                var decoded = new byte[encoded.Length];
                if (!Convert.TryFromBase64String(System.Text.Encoding.ASCII.GetString(encoded), decoded, out var decodedLength) ||
                    decodedLength is <= 0 or > 256 * 1024)
                    throw new UploadProblem(400, "兼容上传分块格式无效。");
                using var buffer = new MemoryStream(decoded, 0, decodedLength, writable: false);
                state = await _resumableUploads.AppendAsync(directory, id, offset, decodedLength, buffer, context.RequestAborted);
            }
            else
            {
                state = await _resumableUploads.AppendAsync(directory, id, offset, length,
                    context.Request.Body, context.RequestAborted);
            }
            await context.Response.WriteAsJsonAsync(new { state.Offset });
        }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task HandleUploadDiagnosticAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        var reason = context.Request.Query["reason"].ToString();
        var transfer = context.Request.Query["transfer"].ToString();
        if (reason is not ("source-read" or "network" or "timeout" or "response" or "prepare") ||
            transfer is not ("binary" or "compatible") ||
            !long.TryParse(context.Request.Query["offset"], out var offset) ||
            !long.TryParse(context.Request.Query["length"], out var length) ||
            length is <= 0 or > ResumableUploadStore.ChunkBytes)
        {
            await ErrorAsync(context, StatusCodes.Status400BadRequest, "上传诊断参数无效。");
            return;
        }
        try
        {
            var failure = new UploadFailure(DateTime.UtcNow, $"sender-{transfer}", 0, length, reason);
            await _resumableUploads.RecordFailureAsync(directory, context.Request.Query["id"].ToString(),
                offset, failure, true, context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task HandleUploadFinishAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        try
        {
            var state = await _resumableUploads.FinishAsync(directory, context.Request.Query["id"].ToString(),
                context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status201Created;
            await context.Response.WriteAsJsonAsync(new { state.Id, state.Complete });
        }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task HandleUploadCancelAsync(HttpContext context)
    {
        var directory = await UploadDirectoryAsync(context);
        if (directory is null) return;
        try
        {
            await _resumableUploads.CancelAsync(directory, context.Request.Query["id"].ToString(),
                context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }
        catch (Exception error) { await UploadErrorAsync(context, error); }
    }

    private async Task<string?> UploadDirectoryAsync(HttpContext context)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "no-store";
        if (context.Request.Headers["X-Kutu-Upload-Token"] != _uploadToken)
        {
            await ErrorAsync(context, StatusCodes.Status403Forbidden, "请从 Kutu 分享页面选择文件上传。");
            return null;
        }
        try
        {
            var (directory, _, error) = ResolvePath(context.Request.Query["path"].ToString());
            if (error != 0) { await ErrorAsync(context, error, "目标文件夹不可访问。"); return null; }
            if (!Directory.Exists(directory))
            {
                await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。");
                return null;
            }
            return directory;
        }
        catch (FileNotFoundException) { await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。"); }
        catch (DirectoryNotFoundException) { await ErrorAsync(context, StatusCodes.Status404NotFound, "目标文件夹不存在。"); }
        catch (UnauthorizedAccessException) { await ErrorAsync(context, StatusCodes.Status403Forbidden, "目标文件夹不可访问。"); }
        catch (IOException) { await ErrorAsync(context, StatusCodes.Status500InternalServerError, "无法读取目标文件夹。"); }
        catch (ArgumentException) { await ErrorAsync(context, StatusCodes.Status400BadRequest, "目标文件夹无效。"); }
        return null;
    }

    private static async Task UploadErrorAsync(HttpContext context, Exception error)
    {
        if (context.RequestAborted.IsCancellationRequested) return;
        var (status, message) = error switch
        {
            UploadProblem problem => (problem.StatusCode, problem.Message),
            UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "没有写入权限。"),
            IOException => (StatusCodes.Status409Conflict, "写入失败，请检查目标磁盘空间和权限。"),
            _ => (StatusCodes.Status500InternalServerError, "上传失败，请稍后重试。")
        };
        if (!context.Response.HasStarted) await ErrorAsync(context, status, message);
    }

    private async Task HandleChecksumAsync(HttpContext context)
    {
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'";
        if (!await _checksumGate.WaitAsync(0, context.RequestAborted))
        {
            await ErrorAsync(context, StatusCodes.Status429TooManyRequests, "正在计算另一个文件的校验值，请稍后再试。");
            return;
        }
        try
        {
            var (path, _, error) = ResolvePath(context.Request.Query["path"].ToString());
            if (error != 0) { await ErrorAsync(context, error, "无法访问文件。"); return; }
            if (!File.Exists(path)) { await ErrorAsync(context, 404, "文件不存在。"); return; }
            await using var file = new FileStream(path!, FileMode.Open, FileAccess.Read, System.IO.FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var sha256 = await SHA256.HashDataAsync(file, context.RequestAborted);
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(Convert.ToHexStringLower(sha256), context.RequestAborted);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (FileNotFoundException) { await ErrorAsync(context, 404, "文件不存在。"); }
        catch (DirectoryNotFoundException) { await ErrorAsync(context, 404, "文件不存在。"); }
        catch (UnauthorizedAccessException) { await ErrorAsync(context, 403, "没有读取权限。"); }
        catch (ArgumentException) { await ErrorAsync(context, 400, "文件路径无效。"); }
        catch (IOException) { await ErrorAsync(context, 409, "文件暂不可读，请稍后再试。"); }
        finally { _checksumGate.Release(); }
    }

    private async Task HandlePreviewAsync(HttpContext context)
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'";
        try
        {
            var (fullPath, _, error) = ResolvePath(context.Request.Query["path"].ToString());
            if (error != 0) { context.Response.StatusCode = error; return; }
            if (!File.Exists(fullPath!)) { context.Response.StatusCode = StatusCodes.Status404NotFound; return; }
            if (!PreviewFiles.CanPreview(fullPath!, new FileInfo(fullPath!).Length))
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }
            if (PreviewFiles.Kind(fullPath!) == "office")
            {
                context.Response.ContentType = "text/plain; charset=utf-8";
                if (!HttpMethods.IsHead(context.Request.Method))
                    await context.Response.WriteAsync(OfficePreview.ReadText(fullPath!));
                return;
            }
            var contentType = PreviewFiles.ContentType(fullPath!);
            if (contentType is null) { context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType; return; }
            await Results.File(fullPath!, contentType, enableRangeProcessing: true).ExecuteAsync(context);
        }
        catch (FileNotFoundException) { context.Response.StatusCode = StatusCodes.Status404NotFound; }
        catch (DirectoryNotFoundException) { context.Response.StatusCode = StatusCodes.Status404NotFound; }
        catch (UnauthorizedAccessException) { context.Response.StatusCode = StatusCodes.Status403Forbidden; }
        catch (IOException) { context.Response.StatusCode = StatusCodes.Status500InternalServerError; }
        catch (InvalidDataException) { context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType; }
        catch (System.Xml.XmlException) { context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType; }
        catch (ArgumentException) { context.Response.StatusCode = StatusCodes.Status400BadRequest; }
    }

    private static async Task SendBrandAssetAsync(HttpContext context, string resourceName, string contentType)
    {
        await using var stream = typeof(ShareServer).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource: {resourceName}");
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.ContentType = contentType;
        context.Response.ContentLength = stream.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
            await stream.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private static async Task ErrorAsync(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(message);
    }

    internal static bool ValidFileName(string name) =>
        name.Length is > 0 and <= 240 &&
        name is not "." and not ".." &&
        name == Path.GetFileName(name) &&
        !name.EndsWith(' ') && !name.EndsWith('.') &&
        !name.Any(c => Path.GetInvalidFileNameChars().Contains(c) || char.IsControl(c)) &&
        !HiddenName(name);

    private static bool HiddenName(string name) =>
        name.StartsWith(".kutu-upload-", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".hg", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(".svn", StringComparison.OrdinalIgnoreCase);

    private (string? Path, string[] Segments, int Error) ResolvePath(string relative)
    {
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s is "." or ".." || s.Contains('\\') || s.Contains(':') ||
                              s.Any(char.IsControl)))
            return (null, segments, StatusCodes.Status400BadRequest);
        if (segments.Any(HiddenName))
            return (null, segments, StatusCodes.Status404NotFound);

        var path = _root;
        foreach (var segment in segments)
        {
            path = Path.GetFullPath(Path.Combine(path, segment));
            if (!IsWithinRoot(path)) return (null, segments, StatusCodes.Status403Forbidden);
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                return (null, segments, StatusCodes.Status403Forbidden);
        }
        return (path, segments, 0);
    }

    private bool IsWithinRoot(string path)
    {
        var prefix = Path.EndsInDirectorySeparator(_root) ? _root : _root + Path.DirectorySeparatorChar;
        return path.Equals(_root, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SendDirectoryAsync(HttpContext context, string directory, string[] segments)
    {
        var items = Directory.EnumerateFileSystemEntries(directory)
            .Where(path => !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) &&
                           !HiddenName(Path.GetFileName(path)))
            .OrderBy(path => !Directory.Exists(path))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .ThenBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        context.Response.Headers["Content-Security-Policy"] = $"default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-{nonce}'; connect-src 'self'; img-src 'self'; frame-src 'self'; media-src 'self'";
        var shareOrigin = NetworkAddresses.GetCurrent().FirstOrDefault()?.HttpOrigin(Port);
        var html = DirectoryPageRenderer.Render(segments, items, _uploadToken, _shareScope, nonce, shareOrigin);
        context.Response.ContentType = "text/html; charset=utf-8";
        if (!HttpMethods.IsHead(context.Request.Method))
            await context.Response.WriteAsync(html);
    }
}
