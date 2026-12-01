using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Kutu.Features.FileShare;
using Kutu.Features.Updates;
using Kutu.Features.RemoteDesktop;
using System.Text.Json;
using System.Security.Cryptography;
using System.IO.Compression;

var scratch = Path.Combine(Path.GetTempPath(), "KutuTests-" + Guid.NewGuid().ToString("N"));
var shared = Path.Combine(scratch, "shared");
Directory.CreateDirectory(shared);
Directory.CreateDirectory(Path.Combine(shared, "子目录"));
Directory.CreateDirectory(Path.Combine(shared, ".git"));
File.WriteAllText(Path.Combine(shared, "a & b.txt"), "hello", Encoding.UTF8);
File.WriteAllText(Path.Combine(shared, "old.jpg"), "image", Encoding.UTF8);
var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9n0m0AAAAASUVORK5CYII=");
File.WriteAllBytes(Path.Combine(shared, "preview.png"), png);
File.WriteAllText(Path.Combine(shared, "unsafe.svg"), "<svg><script>alert(1)</script></svg>");
File.SetLastWriteTimeUtc(Path.Combine(shared, "old.jpg"), new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc));
File.WriteAllText(Path.Combine(shared, "recent-z.txt"), "new", Encoding.UTF8);
File.WriteAllText(Path.Combine(shared, "子目录", "中文.txt"), "nested", Encoding.UTF8);
File.WriteAllText(Path.Combine(scratch, "secret.txt"), "secret", Encoding.UTF8);

var reservation = new TcpListener(IPAddress.Loopback, 0);
reservation.Start();
var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
reservation.Stop();
var server = new ShareServer(shared, port, loopbackOnly: true);
using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
try
{
    Check(RemoteDesktopTools.SupportsHosting("Core") == false &&
          RemoteDesktopTools.SupportsHosting("Professional") == true &&
          RemoteDesktopTools.SupportsHosting("Enterprise") == true &&
          RemoteDesktopTools.SupportsHosting(null) is null, "远程桌面主机系统版本判断");
    Check(RemoteDesktopTools.GetHostAction(new RemoteDesktopStatus("专业版", true, true, 3389, true)) is null &&
          RemoteDesktopTools.GetHostAction(new RemoteDesktopStatus("专业版", true, false, 3389, false))?.Contains("尚未开启") == true &&
          RemoteDesktopTools.GetHostAction(new RemoteDesktopStatus("家庭版", false, false, 3389, false))?.Contains("不支持") == true &&
          RemoteDesktopTools.GetHostAction(new RemoteDesktopStatus("专业版", true, true, 3389, false))?.Contains("未响应") == true,
          "连接引导只提示未完成的条件");
    Check(RemoteDesktopTools.NormalizeTarget(" 192.168.1.23:3390 ") == "192.168.1.23:3390" &&
          RemoteDesktopTools.NormalizeTarget("Office-PC") == "Office-PC" &&
          RemoteDesktopTools.NormalizeTarget("http://192.168.1.23") is null &&
          RemoteDesktopTools.NormalizeTarget("192.168.1.23:0") is null &&
          RemoteDesktopTools.NormalizeTarget("name /admin") is null, "远程连接地址校验");
    var connectionFile = RemoteDesktopTools.BuildConnectionFile("192.168.1.23");
    Check(connectionFile.Contains("full address:s:192.168.1.23") &&
          !connectionFile.Contains("password", StringComparison.OrdinalIgnoreCase) &&
          !connectionFile.Contains("username", StringComparison.OrdinalIgnoreCase) &&
          !connectionFile.Contains("prompt for credentials", StringComparison.OrdinalIgnoreCase) &&
          RemoteDesktopTools.FormatAddress(IPAddress.Parse("192.168.1.23"), 3389) == "192.168.1.23" &&
          RemoteDesktopTools.FormatAddress(IPAddress.Parse("192.168.1.23"), 3390) == "192.168.1.23:3390",
          "连接文件无凭据且自定义端口地址正确");
    var remoteSettings = Path.Combine(scratch, "settings");
    Check(RemoteDesktopTools.LoadLastTarget(remoteSettings) is null, "首次无远程连接记录");
    RemoteDesktopTools.SaveLastTarget(remoteSettings, "192.168.1.23:3390");
    Check(RemoteDesktopTools.LoadLastTarget(remoteSettings) == "192.168.1.23:3390", "记住上次连接地址");
    Check(ShareServer.DefaultPort == 1234, "正式共享端口固定为 1234");
    await server.StartAsync();

    var root = await client.GetStringAsync("/");
    Check(root.Contains("a &amp; b.txt") && root.Contains("子目录") && !root.Contains(".git"),
        "目录列表、HTML 转义和仓库元数据隐藏");
    Check(root.Contains("<summary>上传文件</summary>") && root.Contains("id=\"pick\"") && root.Contains("或拖放到这里"),
        "收起的网页上传入口");
    Check(root.Contains("href=\"/favicon.ico\"") && !root.Contains("brandLogo") &&
          root.Contains("class=\"srOnly\""), "页面保留标签图标并收起大标题");
    var favicon = await client.GetAsync("/favicon.ico");
    Check(favicon.StatusCode == HttpStatusCode.OK && favicon.Content.Headers.ContentType?.MediaType == "image/x-icon" &&
          (await favicon.Content.ReadAsByteArrayAsync()).Length > 0,
        "favicon 可由浏览器读取");
    Check(root.Contains("id=\"search\"") && root.Contains("id=\"kind\"") &&
          root.Contains("id=\"timeFilter\"") && root.Contains("id=\"dateRange\"") &&
          root.Contains("id=\"sort\""), "名称、类型、时间和排序控件");
    Check(root.Contains("data-name=\"old.jpg\" data-kind=\"image\"") &&
          root.Contains("2020-01-02") &&
          root.Contains($"data-size=\"{new FileInfo(Path.Combine(shared, "old.jpg")).Length}\""),
        "文件类型、修改时间和大小元数据");
    Check(root.Contains("class=\"thumb\" src=\"/_kutu/preview?path=preview.png\"") &&
          root.Contains("class=\"actionButton previewAction\"") &&
          root.Contains("aria-label=\"下载 preview.png\"") &&
          !root.Contains("/_kutu/preview?path=unsafe.svg"),
        "图片缩略图、右侧操作与非安全格式回退");
    Check(root.IndexOf("data-name=\"recent-z.txt\"", StringComparison.Ordinal) <
          root.IndexOf("data-name=\"old.jpg\"", StringComparison.Ordinal),
        "默认按最近修改时间倒序");
    Check(root.Contains("id=\"pageSize\"") && root.Contains("id=\"prevPage\"") &&
          root.Contains("id=\"nextPage\"") && root.Contains("id=\"pageInfo\"") &&
          root.Contains("value=\"10\" selected") && root.Contains("value=\"today\" selected"),
        "分页控件及首次打开的默认选项");
    var tokenMatch = Regex.Match(root, "const uploadToken=\"([0-9A-F]+)\";");
    Check(tokenMatch.Success, "网页上传令牌");
    var token = tokenMatch.Groups[1].Value;

    var file = await client.GetAsync("/a%20%26%20b.txt");
    Check(file.StatusCode == HttpStatusCode.OK && await file.Content.ReadAsStringAsync() == "hello",
        "特殊文件名下载");
    Check(file.Content.Headers.ContentDisposition?.DispositionType == "attachment", "附件下载响应头");
    var imagePreview = await client.GetAsync("/_kutu/preview?path=preview.png");
    Check(imagePreview.StatusCode == HttpStatusCode.OK &&
          imagePreview.Content.Headers.ContentType?.MediaType == "image/png" &&
          imagePreview.Content.Headers.ContentDisposition is null &&
          (await imagePreview.Content.ReadAsByteArrayAsync()).SequenceEqual(png),
        "预览图片以内联图像返回");
    var svgPreview = await client.GetAsync("/_kutu/preview?path=unsafe.svg");
    Check(svgPreview.StatusCode == HttpStatusCode.UnsupportedMediaType, "SVG 不直接预览");
    var outsidePreview = await client.GetAsync("/_kutu/preview?path=../secret.txt");
    Check(outsidePreview.StatusCode != HttpStatusCode.OK, "预览路径不能越界");

    var nested = await client.GetAsync("/子目录/中文.txt");
    Check(nested.StatusCode == HttpStatusCode.OK && await nested.Content.ReadAsStringAsync() == "nested",
        "中文路径下载");

    using var head = new HttpRequestMessage(HttpMethod.Head, "/a%20%26%20b.txt");
    var headResponse = await client.SendAsync(head);
    Check(headResponse.StatusCode == HttpStatusCode.OK, "HEAD 请求");

    var traversal = await client.GetAsync("/%2e%2e/secret.txt");
    Check(traversal.StatusCode != HttpStatusCode.OK, "路径越界拒绝");

    var missing = await client.GetAsync("/missing.txt");
    Check(missing.StatusCode == HttpStatusCode.NotFound, "不存在文件返回 404");
    var metadata = await client.GetAsync("/.git/");
    Check(metadata.StatusCode == HttpStatusCode.NotFound, "仓库元数据不可访问");

    var noToken = await Upload("", "new.txt", "uploaded", null);
    Check(noToken.StatusCode == HttpStatusCode.Forbidden, "无令牌上传被拒绝");
    var uploaded = await Upload("", "new.txt", "uploaded", token);
    Check(uploaded.StatusCode == HttpStatusCode.Created && File.ReadAllText(Path.Combine(shared, "new.txt")) == "uploaded",
        "上传到根目录");
    var duplicate = await Upload("", "new.txt", "replacement", token);
    Check(duplicate.StatusCode == HttpStatusCode.Conflict && File.ReadAllText(Path.Combine(shared, "new.txt")) == "uploaded",
        "同名文件不覆盖");
    var childUpload = await Upload("子目录", "friend.txt", "child", token);
    Check(childUpload.StatusCode == HttpStatusCode.Created && File.ReadAllText(Path.Combine(shared, "子目录", "friend.txt")) == "child",
        "上传到当前子目录");
    var badName = await Upload("", "..\\secret.txt", "bad", token);
    Check(badName.StatusCode == HttpStatusCode.BadRequest && File.ReadAllText(Path.Combine(scratch, "secret.txt")) == "secret",
        "上传文件名越界被拒绝");
    var badPath = await Upload("..", "bad.txt", "bad", token);
    Check(badPath.StatusCode == HttpStatusCode.BadRequest, "上传目录越界被拒绝");
    Check(!Directory.EnumerateFiles(shared, ".kutu-upload-*.tmp").Any(), "上传临时文件已清理");

    using var release = JsonDocument.Parse("""
      {"tag_name":"v0.2.0","assets":[{"name":"Kutu-win-x64.exe","size":4,
      "digest":"sha256:88D4266FD4E6338D13B845FCF289579D209C897823B9217DA3E161936F031589",
      "browser_download_url":"https://github.com/KelvinFanXian/Kutu/releases/download/v0.2.0/Kutu-win-x64.exe"}]}
      """);
    Check(ReleaseUpdater.ParseRelease(release.RootElement, new Version(0, 1, 0))?.Version == new Version(0, 2, 0),
        "发现比当前版本新的 GitHub Release");
    Check(ReleaseUpdater.ParseRelease(release.RootElement, new Version(0, 2, 0)) is null,
        "相同版本不提示更新");
    var payload = Encoding.UTF8.GetBytes("test");
    using var updateClient = new HttpClient(new FixedResponseHandler(payload));
    var updater = new ReleaseUpdater(updateClient);
    var updateInfo = new AvailableUpdate(new Version(0, 2, 0),
        new Uri("https://github.com/KelvinFanXian/Kutu/releases/download/v0.2.0/Kutu-win-x64.exe"),
        payload.Length, Convert.ToHexString(SHA256.HashData(payload)));
    var updateFolder = Path.Combine(scratch, "updates");
    var updatePath = await updater.DownloadAsync(updateInfo, destinationDirectory: updateFolder);
    Check(File.ReadAllBytes(updatePath).SequenceEqual(payload), "更新包流式下载并校验 SHA-256");
    try
    {
        await updater.DownloadAsync(updateInfo with { Sha256 = new string('0', 64) }, destinationDirectory: updateFolder);
        throw new Exception("FAIL: 损坏更新包未被拒绝");
    }
    catch (InvalidDataException)
    {
        Check(Directory.EnumerateFiles(updateFolder).Count() == 1, "损坏更新包被拒绝并清理临时文件");
    }
    var oldExe = Path.Combine(scratch, "Kutu.exe");
    var newExe = Path.Combine(scratch, "new.exe");
    File.WriteAllText(oldExe, "old");
    File.WriteAllText(newExe, "new");
    UpdateInstaller.ReplaceFile(newExe, oldExe);
    Check(File.ReadAllText(oldExe) == "new" &&
          File.ReadAllText(Path.Combine(scratch, "Kutu.previous.exe")) == "old",
          "更新文件替换并保留旧版备份");

    using var zipMemory = new MemoryStream();
    using (var archive = new ZipArchive(zipMemory, ZipArchiveMode.Create, leaveOpen: true))
    using (var writer = new StreamWriter(archive.CreateEntry("Kutu.exe").Open()))
        writer.Write("mirrored version");
    var zipBytes = zipMemory.ToArray();
    using var dualClient = new HttpClient(new DualSourceHandler(zipBytes));
    var dualUpdater = new ReleaseUpdater(dualClient);
    var choice = await dualUpdater.CheckAsync(new Version(0, 1, 0));
    Check(choice is { Mirrors.Count: 2 } && choice.PreferredSource == "Gitee",
        "两处同版本更新包中优先选择连接更快的 Gitee");
    var mirrorExe = await dualUpdater.DownloadBestAsync(choice!, destinationDirectory: updateFolder);
    Check(File.ReadAllText(mirrorExe) == "mirrored version", "校验并解包 Gitee ZIP 更新包");
    using var fallbackClient = new HttpClient(new DualSourceHandler(zipBytes, failGiteeDownload: true));
    var fallbackUpdater = new ReleaseUpdater(fallbackClient);
    var fallbackChoice = await fallbackUpdater.CheckAsync(new Version(0, 1, 0));
    Check(fallbackChoice?.PreferredSource == "Gitee", "故障源在测速阶段仍可被选中");
    var fallbackExe = await fallbackUpdater.DownloadBestAsync(fallbackChoice!, destinationDirectory: updateFolder);
    Check(File.ReadAllText(fallbackExe) == "test", "首选源下载失败后自动回退 GitHub");
    using var slowerGiteeClient = new HttpClient(new DualSourceHandler(zipBytes, slowGiteeProbe: true));
    var githubFirst = await new ReleaseUpdater(slowerGiteeClient).CheckAsync(new Version(0, 1, 0));
    Check(githubFirst?.PreferredSource == "GitHub", "GitHub 连接更快时优先使用 GitHub");
    using var offlineGiteeClient = new HttpClient(new DualSourceHandler(zipBytes, failGiteeMetadata: true));
    var githubOnly = await new ReleaseUpdater(offlineGiteeClient).CheckAsync(new Version(0, 1, 0));
    Check(githubOnly is { Mirrors.Count: 1 } && githubOnly.PreferredSource == "GitHub",
        "Gitee 不可用时仍可发现 GitHub 更新");

    var ipv4Reservation = new TcpListener(IPAddress.Loopback, 0);
    ipv4Reservation.Start();
    var ipv4Port = ((IPEndPoint)ipv4Reservation.LocalEndpoint).Port;
    ipv4Reservation.Stop();
    using (var ipv4OnlyServer = new ShareServer(shared, ipv4Port))
    {
        await ipv4OnlyServer.StartAsync();
        using var ipv4Client = new HttpClient(new HttpClientHandler { UseProxy = false })
        { BaseAddress = new Uri($"http://127.0.0.1:{ipv4Port}/") };
        Check((await ipv4Client.GetAsync("/")).StatusCode == HttpStatusCode.OK,
            "局域网 IPv4 分享仍可访问");
        using var ipv6Probe = new TcpClient(AddressFamily.InterNetworkV6);
        var ipv6Accepted = false;
        try { await ipv6Probe.ConnectAsync(IPAddress.IPv6Loopback, ipv4Port); ipv6Accepted = true; }
        catch (SocketException) { }
        Check(!ipv6Accepted, "文件分享不监听 IPv6 地址");
        await ipv4OnlyServer.StopAsync();
    }

    await server.StopAsync();
    Console.WriteLine("PASS: all integration checks");
}
finally
{
    server.Dispose();
    Directory.Delete(scratch, recursive: true);
}

async Task<HttpResponseMessage> Upload(string path, string name, string body, string? token)
{
    var url = "/_kutu/upload?path=" + Uri.EscapeDataString(path) + "&name=" + Uri.EscapeDataString(name);
    using var request = new HttpRequestMessage(HttpMethod.Post, url)
    {
        Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body))
    };
    if (token is not null) request.Headers.Add("X-Kutu-Upload-Token", token);
    return await client.SendAsync(request);
}

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"FAIL: {name}");
    Console.WriteLine($"PASS: {name}");
}

sealed class FixedResponseHandler(byte[] bytes) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
}

sealed class DualSourceHandler(byte[] zipBytes, bool failGiteeDownload = false,
    bool slowGiteeProbe = false, bool failGiteeMetadata = false) : HttpMessageHandler
{
    private const string GithubUrl = "https://github.com/KelvinFanXian/Kutu/releases/download/v0.2.0/Kutu-win-x64.exe";
    private const string GiteeUrl = "https://gitee.com/KelvinFan/kutu/releases/download/v0.2.0/Kutu-win-x64.zip";
    private const string ChecksumUrl = GiteeUrl + ".sha256";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var zipHash = Convert.ToHexString(SHA256.HashData(zipBytes));
        var shaFile = Encoding.ASCII.GetBytes(zipHash + "  Kutu-win-x64.zip\n");
        if (url.Contains("api.github.com"))
            return Json(new { tag_name = "v0.2.0", assets = new[] {
                new { name = "Kutu-win-x64.exe", size = 4, digest = "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("test"))), browser_download_url = GithubUrl }
            } });
        if (url.EndsWith("releases/latest", StringComparison.Ordinal))
        {
            if (failGiteeMetadata) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return Json(new { id = 42, tag_name = "v0.2.0" });
        }
        if (url.EndsWith("/releases/42/attach_files", StringComparison.Ordinal))
            return Json(new[] {
                new { name = "Kutu-win-x64.zip", size = zipBytes.Length, browser_download_url = GiteeUrl },
                new { name = "Kutu-win-x64.zip.sha256", size = shaFile.Length, browser_download_url = ChecksumUrl }
            });
        if (url == ChecksumUrl) return Bytes(shaFile);
        if (url == GiteeUrl)
        {
            if (slowGiteeProbe && request.Headers.Range is not null) await Task.Delay(160, cancellationToken);
            return failGiteeDownload && request.Headers.Range is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : Bytes(zipBytes);
        }
        if (url == GithubUrl)
        {
            if (request.Headers.Range is not null) await Task.Delay(80, cancellationToken);
            return Bytes(Encoding.UTF8.GetBytes("test"));
        }
        throw new Exception("Unexpected update URL: " + url);
    }

    private static HttpResponseMessage Json<T>(T value) => Bytes(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
    private static HttpResponseMessage Bytes(byte[] value) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(value) };
}
