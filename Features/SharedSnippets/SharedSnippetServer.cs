using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Kutu.Features.SharedSnippets;

internal sealed class SharedSnippetServer : IDisposable
{
    internal const int DefaultPort = 1235;
    private const string DeviceCookie = "kutu_device";
    private readonly SharedSnippetStore _store;
    private readonly bool _loopbackOnly;
    private readonly string _writeToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private WebApplication? _app;

    internal int Port { get; }

    internal SharedSnippetServer(SharedSnippetStore store, int port = DefaultPort, bool loopbackOnly = false)
    {
        _store = store;
        _loopbackOnly = loopbackOnly;
        Port = port;
    }

    internal async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [], ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.ConfigureKestrel(options =>
        {
            if (_loopbackOnly) options.ListenLocalhost(Port);
            else options.Listen(IPAddress.Any, Port);
            options.Limits.MaxRequestBodySize = 32 * 1024;
        });
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'";
            await next();
        });
        app.MapGet("/", (HttpContext context) =>
        {
            var deviceId = GetDeviceId(context);
            var html = ReadText("Kutu.SharedSnippets.Index")
                .Replace("__KUTU_TOKEN__", _writeToken, StringComparison.Ordinal)
                .Replace("__DEVICE_SHORT__", deviceId[..8], StringComparison.Ordinal);
            return Results.Content(html, "text/html; charset=utf-8");
        });
        app.MapGet("/app.css", () => Results.Content(ReadText("Kutu.SharedSnippets.Css"), "text/css; charset=utf-8"));
        app.MapGet("/app.js", () => Results.Content(ReadText("Kutu.SharedSnippets.Js"), "text/javascript; charset=utf-8"));
        app.MapGet("/favicon.ico", () => Results.Bytes(ReadBytes("Kutu.Brand.Favicon"), "image/x-icon"));
        app.MapGet("/api/items", (HttpContext context) =>
        {
            var parsed = int.TryParse(context.Request.Query["page"], out var page) ? page : 1;
            return Results.Json(_store.Search(context.Request.Query["q"], Math.Clamp(parsed, 1, 1000)));
        });
        app.MapPost("/api/items", async (HttpContext context) =>
        {
            if (context.Request.Headers["X-Kutu-Token"] != _writeToken)
                return Results.Text("请从共享词条网页提交。", statusCode: 403);
            if (context.Request.ContentLength is > 32 * 1024)
                return Results.Text("内容过长。", statusCode: 413);
            if (context.Request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) != true)
                return Results.Text("请使用网页提交词条。", statusCode: 415);
            try
            {
                var request = await JsonSerializer.DeserializeAsync<CreateSnippetRequest>(context.Request.Body,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web), context.RequestAborted);
                var deviceId = GetDeviceId(context);
                var remoteIp = context.Connection.RemoteIpAddress;
                var sourceIp = remoteIp is null ? "未知" :
                    (remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp).ToString();
                var item = _store.Add(request?.Title, request?.Body, deviceId, sourceIp);
                return Results.Json(item, statusCode: 201);
            }
            catch (JsonException) { return Results.Text("提交内容格式无效。", statusCode: 400); }
            catch (ArgumentException ex) { return Results.Text(ex.Message, statusCode: 400); }
            catch (IOException) { return Results.Text("保存失败，请检查本机磁盘。", statusCode: 500); }
        });
        try { await app.StartAsync(); _app = app; }
        catch { await app.DisposeAsync(); throw; }
    }

    internal async Task StopAsync()
    {
        if (_app is null) return;
        var app = _app;
        _app = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await app.StopAsync(timeout.Token).ConfigureAwait(false); }
        finally { await app.DisposeAsync().ConfigureAwait(false); }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private static string GetDeviceId(HttpContext context)
    {
        var existing = context.Request.Cookies[DeviceCookie];
        if (existing is { Length: 32 } && existing.All(Uri.IsHexDigit)) return existing.ToLowerInvariant();
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        context.Response.Cookies.Append(DeviceCookie, id, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365)
        });
        return id;
    }

    private static string ReadText(string name) => System.Text.Encoding.UTF8.GetString(ReadBytes(name));

    private static byte[] ReadBytes(string name)
    {
        using var stream = typeof(SharedSnippetServer).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"缺少网页资源：{name}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed record CreateSnippetRequest(string? Title, string? Body);
}
