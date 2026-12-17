using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Kutu.Features.FileShare;
using Kutu.Features.Updates;
using Kutu.Features.RemoteDesktop;
using Kutu.Features.ClipboardHistory;
using Kutu.Features.SharedSnippets;
using Kutu.Features.Startup;
using Kutu.Features.Notebook;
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
File.WriteAllText(Path.Combine(shared, "note.md"), "# 预览内容\n第二行", Encoding.UTF8);
File.WriteAllText(Path.Combine(shared, "page.html"), "<script>alert('unsafe')</script>", Encoding.UTF8);
File.WriteAllBytes(Path.Combine(shared, "sample.pdf"), Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF"));
File.WriteAllBytes(Path.Combine(shared, "sample.mp3"), [1, 2, 3, 4]);
File.WriteAllBytes(Path.Combine(shared, "setup.exe"), [1, 2, 3]);
using (var documentArchive = ZipFile.Open(Path.Combine(shared, "note.docx"), ZipArchiveMode.Create))
{
    using var writer = new StreamWriter(documentArchive.CreateEntry("word/document.xml").Open(), Encoding.UTF8);
    writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Word 预览内容</w:t></w:r></w:p></w:body></w:document>");
}
using (var workbookArchive = ZipFile.Open(Path.Combine(shared, "table.xlsx"), ZipArchiveMode.Create))
{
    using var writer = new StreamWriter(workbookArchive.CreateEntry("xl/worksheets/sheet1.xml").Open(), Encoding.UTF8);
    writer.Write("<worksheet><sheetData><row><c t=\"inlineStr\"><is><t>Excel 预览内容</t></is></c></row></sheetData></worksheet>");
}
using (var presentationArchive = ZipFile.Open(Path.Combine(shared, "slides.pptx"), ZipArchiveMode.Create))
{
    using var writer = new StreamWriter(presentationArchive.CreateEntry("ppt/slides/slide1.xml").Open(), Encoding.UTF8);
    writer.Write("<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><p:sp><a:p><a:r><a:t>PowerPoint 预览内容</a:t></a:r></a:p></p:sp></p:sld>");
}
File.WriteAllText(Path.Combine(shared, "unsafe.svg"), "<svg><script>alert(1)</script></svg>");
File.SetLastWriteTimeUtc(Path.Combine(shared, "old.jpg"), new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc));
File.WriteAllText(Path.Combine(shared, "recent-z.txt"), "new", Encoding.UTF8);
File.WriteAllText(Path.Combine(shared, "子目录", "中文.txt"), "nested", Encoding.UTF8);
File.WriteAllText(Path.Combine(shared, "子目录", "中文 #1.txt"), "shared link", Encoding.UTF8);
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
    Check(RemoteDesktopTools.FormatAddress(IPAddress.Parse("192.168.1.23"), 3389) == "192.168.1.23" &&
          RemoteDesktopTools.FormatAddress(IPAddress.Parse("192.168.1.23"), 3390) == "192.168.1.23:3390",
          "默认与自定义端口地址正确");
    Check(RemoteDesktopTools.BuildRunCommand(IPAddress.Parse("192.168.1.23"), 3389) == "mstsc /v:192.168.1.23" &&
          RemoteDesktopTools.BuildRunCommand(IPAddress.Parse("192.168.1.23"), 3390) == "mstsc /v:192.168.1.23:3390",
          "Win + R 连接命令包含当前地址和端口");
    var launchPath = Path.Combine(scratch, "Kutu.exe");
    File.WriteAllText(launchPath, "test");
    Check(AutoStartManager.BuildRunCommand(launchPath) == $"\"{launchPath}\"",
          "开机自启登记完整 Kutu 程序路径");
    var remoteSettings = Path.Combine(scratch, "settings");
    Check(RemoteDesktopTools.LoadLastTarget(remoteSettings) is null, "首次无远程连接记录");
    RemoteDesktopTools.SaveLastTarget(remoteSettings, "192.168.1.23:3390");
    Check(RemoteDesktopTools.LoadLastTarget(remoteSettings) == "192.168.1.23:3390", "记住上次连接地址");
    Check(ShareFolderPreference.Load(remoteSettings) is null, "首次启动没有共享文件夹记录");
    var rememberedFolder = Path.Combine(shared, "子目录 空格");
    ShareFolderPreference.Save(remoteSettings, shared);
    ShareFolderPreference.Save(remoteSettings, rememberedFolder);
    Check(ShareFolderPreference.Load(remoteSettings) == rememberedFolder,
        "记住最近选过的文件夹，即使磁盘暂时不可用也保留路径");
    Check(UpdateInstaller.CreateRelaunchInfo(launchPath, rememberedFolder).ArgumentList
            .SequenceEqual([UpdateInstaller.ResumeFileShareArgument, rememberedFolder]) &&
          UpdateInstaller.CreateRelaunchInfo(launchPath, null).ArgumentList.Count == 0,
        "更新重启只对原本正在分享的目录携带恢复参数，保留中文与空格");
    var historyPath = Path.Combine(scratch, "clipboard-history.json");
    var history = new ClipboardHistoryStore(historyPath);
    Check(!history.Enabled && !history.Record("默认不记录"), "剪贴板历史首次默认关闭");
    history.SetEnabled(true);
    Check(history.Record("第一条") && !history.Record("第一条") && history.Record("第二条") &&
          history.Search("第一").Single().Text == "第一条", "剪贴板纯文本去重与搜索");
    await history.FlushAsync();
    var reopenedHistory = new ClipboardHistoryStore(historyPath);
    Check(reopenedHistory.Enabled && reopenedHistory.Count == 2, "剪贴板历史和开关持久保存");
    reopenedHistory.Clear();
    await reopenedHistory.FlushAsync();
    Check(new ClipboardHistoryStore(historyPath).Count == 0, "清空剪贴板历史");
    var largeHistoryPath = Path.Combine(scratch, "clipboard-large.json");
    var largeHistory = new ClipboardHistoryStore(largeHistoryPath, totalTextLimit: 300_000);
    largeHistory.SetEnabled(true);
    var firstLarge = "第一段" + new string('文', 200_000);
    var secondLarge = "第二段" + new string('字', 200_000);
    Check(largeHistory.Record(firstLarge) && largeHistory.Record(secondLarge) &&
          largeHistory.Count == 1 && largeHistory.Search("第二段").Single().Text == secondLarge,
          "大段文字按总量淘汰旧记录并可搜索完整内容");
    Check(!largeHistory.Record(new string('超', ClipboardHistoryStore.MaxTextLength + 1)),
          "超过单条上限的文字不加入历史");
    await largeHistory.FlushAsync();
    Check(new ClipboardHistoryStore(largeHistoryPath, totalTextLimit: 300_000).Search("第二段").Single().Text == secondLarge,
          "大段文字合并写入后可完整恢复");
    Check(new FileInfo(largeHistoryPath).Length < 900_000,
          "中文大段文字以紧凑 UTF-8 保存，不产生六倍转义体积");
    for (var i = 0; i < 100; i++) largeHistory.Record($"快速复制{i}");
    largeHistory.Clear();
    largeHistory.Record("最终保留的内容");
    await largeHistory.FlushAsync();
    Check(new ClipboardHistoryStore(largeHistoryPath, totalTextLimit: 300_000).Search(null).Single().Text == "最终保留的内容",
          "频繁复制与清空后只持久化最终历史");
    var finalEntry = largeHistory.Search(null).Single();
    Check(largeHistory.Remove(finalEntry.Id) && largeHistory.Count == 0 && !largeHistory.Remove(finalEntry.Id),
          "可删除单条剪贴历史，重复删除不影响数据");
    await largeHistory.FlushAsync();
    Check(new ClipboardHistoryStore(largeHistoryPath, totalTextLimit: 300_000).Count == 0,
          "单条删除在重启后保持生效");

    var notebookPath = Path.Combine(scratch, "notebook", "pages.json");
    var notebook = new NotebookStore(notebookPath);
    Check(notebook.Pages.Count == 1 && notebook.CurrentPage.Body == "" && notebook.SelectedIndex == 0,
        "纸页笔记首次打开显示空白页");
    notebook.UpdateBody("今天的记录\n第二行");
    notebook.AddPage();
    notebook.UpdateBody("下一页内容");
    notebook.RememberCity("成都");
    Check(notebook.SelectPage(0) && notebook.CurrentPage.Body.Contains("第二行") &&
          !notebook.SelectPage(-1), "纸页笔记可翻页且不会跳到无效页码");
    var weatherJson = JsonDocument.Parse("""
        {"current":{"weather_code":2},"daily":{"temperature_2m_min":[7.4],"temperature_2m_max":[13.2]}}
        """);
    var sampleWeather = NotebookWeatherService.ParseForecast(weatherJson.RootElement, "成都");
    notebook.UpdateWeather(notebook.CurrentPage.Id, sampleWeather);
    await notebook.FlushAsync();
    var reopenedNotebook = new NotebookStore(notebookPath);
    Check(reopenedNotebook.Pages.Count == 2 && reopenedNotebook.SelectedIndex == 0 &&
          reopenedNotebook.CurrentPage.Body == "今天的记录\n第二行" &&
          reopenedNotebook.CurrentPage.Weather?.City == "成都" &&
          reopenedNotebook.LastCity == "成都", "纸页笔记自动保存正文、页码与天气");
    Check(sampleWeather.Condition == "多云" && sampleWeather.LowCelsius == 7 &&
          sampleWeather.HighCelsius == 13, "天气代码与温度范围正确显示");
    using (var hazeJson = JsonDocument.Parse("""
        {"current_condition":[{"weatherCode":"149"}],"weather":[{"mintempC":"12","maxtempC":"19"}]}
        """))
        Check(NotebookWeatherService.ParseWttr(hazeJson.RootElement, "成都").Condition == "霾",
            "备用来源的霾天气代码正确显示");
    using (var unknownJson = JsonDocument.Parse("""
        {"current_condition":[{"weatherCode":"999"}],"weather":[{"mintempC":"12","maxtempC":"19"}]}
        """))
    {
        var rejected = false;
        try { NotebookWeatherService.ParseWttr(unknownJson.RootElement, "成都"); }
        catch (JsonException) { rejected = true; }
        Check(rejected, "无法识别的天气不写入笔记");
    }
    using (var weatherClient = new HttpClient(new WeatherFallbackHandler()))
    {
        var fallback = await new NotebookWeatherService(weatherClient).FetchBestAsync("成都");
        Check(fallback.Weather is { Source: "wttr.in", Condition: "多云", LowCelsius: 12, HighCelsius: 19 },
            "两个天气来源并行请求，主来源失败时采用备用来源");
    }
    reopenedNotebook.DeleteCurrentPage();
    await reopenedNotebook.FlushAsync();
    Check(new NotebookStore(notebookPath).Pages.Single().Body == "下一页内容",
        "删除当前页后保留其余笔记并持久化");
    reopenedNotebook.DeleteCurrentPage();
    await reopenedNotebook.FlushAsync();
    Check(new NotebookStore(notebookPath).Pages.Single().Body == "",
        "删除最后一页时保留空白页");
    File.WriteAllText(notebookPath, "{broken json", Encoding.UTF8);
    var damagedNotebook = new NotebookStore(notebookPath);
    Check(damagedNotebook.LoadWarning is not null && damagedNotebook.Pages.Count == 1 &&
          Directory.GetFiles(Path.GetDirectoryName(notebookPath)!, "pages-recovery-*.json").Length == 1,
        "损坏的笔记文件保留恢复副本，不阻止打开空白页");

    var snippetPath = Path.Combine(scratch, "shared-snippets.json");
    var snippetStore = new SharedSnippetStore(snippetPath, capacity: 3);
    const string deviceId = "0123456789abcdef0123456789abcdef";
    for (var i = 1; i <= 4; i++) snippetStore.Add($"标题{i}", $"正文{i}", deviceId, "127.0.0.1");
    var snippetPage = snippetStore.Search(null, 1);
    Check(SharedSnippetStore.MaxItems == 1000 && snippetPage.Total == 3 &&
          snippetPage.Items[0].Title == "标题4" && !snippetPage.Items.Any(x => x.Title == "标题1") &&
          snippetPage.Items[0].DeviceId == deviceId, "共享词条容量与最早记录淘汰");
    Check(new SharedSnippetStore(snippetPath, capacity: 3).Search("正文3", 1).Items.Single().Title == "标题3",
        "共享词条持久保存与内容搜索");
    var snippetReservation = new TcpListener(IPAddress.Loopback, 0);
    snippetReservation.Start();
    var snippetPort = ((IPEndPoint)snippetReservation.LocalEndpoint).Port;
    snippetReservation.Stop();
    using (var snippetServer = new SharedSnippetServer(snippetStore, snippetPort, loopbackOnly: true))
    {
        await snippetServer.StartAsync();
        using var snippetClient = new HttpClient(new HttpClientHandler { UseCookies = true, UseProxy = false })
        { BaseAddress = new Uri($"http://127.0.0.1:{snippetPort}/") };
        var snippetHtml = await snippetClient.GetStringAsync("/");
        var snippetToken = Regex.Match(snippetHtml, "name=\"kutu-token\" content=\"([0-9A-F]+)\"").Groups[1].Value;
        Check(snippetToken.Length == 64 && snippetHtml.Contains("本浏览器 ID") &&
              !snippetHtml.Contains("电脑名") && (await snippetClient.GetStringAsync("/app.js")).Contains("/api/items?page="),
            "共享网页资源、自动设备 ID 与写入令牌");
        using var deniedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items")
        { Content = new StringContent("{\"title\":\"x\",\"body\":\"y\"}", Encoding.UTF8, "application/json") };
        Check((await snippetClient.SendAsync(deniedRequest)).StatusCode == HttpStatusCode.Forbidden,
            "共享词条无页面令牌时拒绝写入");
        using var postRequest = new HttpRequestMessage(HttpMethod.Post, "/api/items")
        { Content = new StringContent("{\"title\":\"新词条\",\"body\":\"测试内容\"}", Encoding.UTF8, "application/json") };
        postRequest.Headers.Add("X-Kutu-Token", snippetToken);
        var postResponse = await snippetClient.SendAsync(postRequest);
        Check(postResponse.StatusCode == HttpStatusCode.Created, "共享词条可通过网页接口写入");
        using var posted = JsonDocument.Parse(await postResponse.Content.ReadAsStringAsync());
        Check(posted.RootElement.GetProperty("deviceId").GetString()?.Length == 32 &&
              posted.RootElement.GetProperty("sourceIp").GetString() == "127.0.0.1", "记录设备 ID 和访问 IP");
        using var listed = JsonDocument.Parse(await snippetClient.GetStringAsync("/api/items?q=%E6%96%B0%E8%AF%8D%E6%9D%A1"));
        Check(listed.RootElement.GetProperty("total").GetInt32() == 1 &&
              listed.RootElement.GetProperty("items")[0].GetProperty("body").GetString() == "测试内容",
            "共享词条网页搜索与读取");
        await snippetServer.StopAsync();
    }
    Check(ShareServer.DefaultPort == 1234, "正式共享端口固定为 1234");
    await server.StartAsync();

    var root = await client.GetStringAsync("/");
    Check(root.Contains("a &amp; b.txt") && root.Contains("子目录") && !root.Contains(".git"),
        "目录列表、HTML 转义和仓库元数据隐藏");
    Check(root.Contains("id=\"uploadSummary\">上传文件</summary>") && root.Contains("id=\"pick\"") && root.Contains("或拖放到这里"),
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
          root.Contains("class=\"itemText previewTrigger\"") &&
          root.Contains("data-preview-kind=\"pdf\"") &&
          root.Contains("data-preview-kind=\"office\"") &&
          root.Contains("aria-label=\"下载 preview.png\"") &&
          !root.Contains("/_kutu/preview?path=unsafe.svg"),
        "文件名称优先预览、右侧下载及非安全格式回退");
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
    var markdownPreview = await client.GetAsync("/_kutu/preview?path=note.md");
    Check(markdownPreview.StatusCode == HttpStatusCode.OK &&
          markdownPreview.Content.Headers.ContentType?.MediaType == "text/plain" &&
          (await markdownPreview.Content.ReadAsStringAsync()).Contains("第二行"),
        "Markdown 作为文字预览");
    var htmlPreview = await client.GetAsync("/_kutu/preview?path=page.html");
    Check(htmlPreview.Content.Headers.ContentType?.MediaType == "text/plain" &&
          htmlPreview.Headers.GetValues("X-Content-Type-Options").Single() == "nosniff",
        "HTML 只显示源码，不作为网页执行");
    var pdfPreview = await client.GetAsync("/_kutu/preview?path=sample.pdf");
    Check(pdfPreview.Content.Headers.ContentType?.MediaType == "application/pdf" &&
          pdfPreview.Content.Headers.ContentDisposition is null, "PDF 以内联方式预览");
    using var audioRange = new HttpRequestMessage(HttpMethod.Get, "/_kutu/preview?path=sample.mp3");
    audioRange.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1, 2);
    var audioPreview = await client.SendAsync(audioRange);
    Check(audioPreview.StatusCode == HttpStatusCode.PartialContent &&
          (await audioPreview.Content.ReadAsByteArrayAsync()).SequenceEqual(new byte[] { 2, 3 }),
        "音频预览支持按范围读取");
    var officePreview = await client.GetAsync("/_kutu/preview?path=note.docx");
    Check(officePreview.StatusCode == HttpStatusCode.OK &&
          officePreview.Content.Headers.ContentType?.MediaType == "text/plain" &&
          (await officePreview.Content.ReadAsStringAsync()).Contains("Word 预览内容"),
        "Word 文档提取文字预览");
    Check((await client.GetStringAsync("/_kutu/preview?path=table.xlsx")).Contains("Excel 预览内容") &&
          (await client.GetStringAsync("/_kutu/preview?path=slides.pptx")).Contains("PowerPoint 预览内容"),
        "Excel 和 PowerPoint 提取文字预览");
    Check((await client.GetAsync("/_kutu/preview?path=setup.exe")).StatusCode == HttpStatusCode.UnsupportedMediaType,
        "安装包不在网页执行或预览");
    var outsidePreview = await client.GetAsync("/_kutu/preview?path=../secret.txt");
    Check(outsidePreview.StatusCode != HttpStatusCode.OK, "预览路径不能越界");

    var nested = await client.GetAsync("/子目录/中文.txt");
    Check(nested.StatusCode == HttpStatusCode.OK && await nested.Content.ReadAsStringAsync() == "nested",
        "中文路径下载");
    using var aliasRequest = new HttpRequestMessage(HttpMethod.Get, "/子目录/");
    aliasRequest.Headers.Host = "files.home:4321";
    using var aliasResponse = await client.SendAsync(aliasRequest);
    var linkedDirectory = await aliasResponse.Content.ReadAsStringAsync();
    var linkedPath = "/" + Uri.EscapeDataString("子目录") + "/" + Uri.EscapeDataString("中文 #1.txt");
    using var linkedFile = await client.GetAsync(linkedPath);
    var recommendedOrigin = NetworkAddresses.GetCurrent().FirstOrDefault()?.HttpOrigin(port);
    Check(aliasResponse.IsSuccessStatusCode &&
          linkedDirectory.Contains($"const shareOrigin={JsonSerializer.Serialize(recommendedOrigin)};") &&
          !linkedDirectory.Contains("files.home") &&
          linkedDirectory.Contains("class=\"actionButton shareAction\"") &&
          linkedDirectory.Contains($"data-download=\"{linkedPath}\"") &&
          linkedFile.Content.Headers.ContentDisposition?.DispositionType == "attachment" &&
          await linkedFile.Content.ReadAsStringAsync() == "shared link",
        "主机别名访问时输出推荐 IP，保留子目录和文件名中的特殊字符");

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

    var sessionResponse = await PostUpload("/_kutu/upload/session?name=large.bin&size=11&modified=123", null, token);
    using var sessionJson = JsonDocument.Parse(await sessionResponse.Content.ReadAsStringAsync());
    var uploadId = sessionJson.RootElement.GetProperty("id").GetString()!;
    Check(sessionResponse.StatusCode == HttpStatusCode.OK && uploadId.Length == 32 &&
          sessionJson.RootElement.GetProperty("offset").GetInt64() == 0,
        "大文件上传创建可持久化的续传会话");
    var firstChunk = await PostUpload($"/_kutu/upload/chunk?id={uploadId}&offset=0", Encoding.UTF8.GetBytes("hello"), token);
    Check(firstChunk.StatusCode == HttpStatusCode.OK &&
          JsonDocument.Parse(await firstChunk.Content.ReadAsStringAsync()).RootElement.GetProperty("offset").GetInt64() == 5,
        "上传分块后只确认已经写入的字节数");
    Check((await PostUpload($"/_kutu/upload/chunk?id={uploadId}&offset=0", Encoding.UTF8.GetBytes("bad"), token))
          .StatusCode == HttpStatusCode.PreconditionFailed, "重复分块不会覆盖已确认内容");
    Check((await PostUpload($"/_kutu/upload/finish?id={uploadId}", null, token)).StatusCode == HttpStatusCode.Conflict,
        "未传完整时不能提前完成文件");
    // Simulate bytes left on disk by a connection lost partway through the next chunk.
    File.AppendAllText(Path.Combine(shared, $".kutu-upload-{uploadId}.tmp"), "partial");
    var resumed = await PostUpload($"/_kutu/upload/session?name=large.bin&size=11&modified=123&id={uploadId}", null, token);
    Check(JsonDocument.Parse(await resumed.Content.ReadAsStringAsync()).RootElement.GetProperty("offset").GetInt64() == 5 &&
          !(await client.GetStringAsync("/")).Contains(uploadId),
        "断线后恢复确认位置，临时文件不出现在分享列表");
    Check((await PostUpload($"/_kutu/upload/verify?id={uploadId}&offset=0", "hello"u8.ToArray(), token)).StatusCode
          == HttpStatusCode.NoContent &&
          (await PostUpload($"/_kutu/upload/verify?id={uploadId}&offset=0", "other"u8.ToArray(), token)).StatusCode
          == HttpStatusCode.Conflict,
        "续传时抽检原文件内容，拒绝同长度的错误文件");
    Check((await PostUpload($"/_kutu/upload/chunk?id={uploadId}&offset=5&encoding=base64", "invalid!"u8.ToArray(), token))
          .StatusCode == HttpStatusCode.BadRequest, "格式错误的兼容分块不会改变确认位置");
    var uploadMetadataPath = Path.Combine(shared, $".kutu-upload-{uploadId}.json");
    using (var metadataRead = File.Open(uploadMetadataPath, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        var savingChunk = PostUpload($"/_kutu/upload/chunk?id={uploadId}&offset=5&encoding=base64",
            Encoding.ASCII.GetBytes(Convert.ToBase64String(" world"u8)), token);
        await Task.Delay(100);
        metadataRead.Dispose();
        using var savedChunk = await savingChunk;
        Check(savedChunk.StatusCode == HttpStatusCode.OK, "进度记录被短暂占用后仍能确认兼容分块");
    }
    Check((await PostUpload($"/_kutu/upload/finish?id={uploadId}", null, token)).StatusCode == HttpStatusCode.Created &&
          File.ReadAllText(Path.Combine(shared, "large.bin")) == "hello world", "完整文件才显示在目标文件夹");
    var completed = await PostUpload($"/_kutu/upload/session?name=large.bin&size=11&modified=123&id={uploadId}", null, token);
    Check(JsonDocument.Parse(await completed.Content.ReadAsStringAsync()).RootElement.GetProperty("complete").GetBoolean(),
        "完成响应丢失后再次查询仍能确认上传成功");
    var checksum = await client.GetStringAsync("/_kutu/checksum?path=large.bin");
    Check(checksum == Convert.ToHexStringLower(SHA256.HashData("hello world"u8)) &&
          (await client.GetAsync("/_kutu/checksum?path=../secret.txt")).StatusCode != HttpStatusCode.OK,
        "按需计算完整文件 SHA-256，且校验路径不能越界");
    var cancelSession = await PostUpload("/_kutu/upload/session?name=cancel.bin&size=10&modified=124", null, token);
    var cancelId = JsonDocument.Parse(await cancelSession.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    Check((await PostUpload($"/_kutu/upload/cancel?id={cancelId}", null, token)).StatusCode == HttpStatusCode.NoContent &&
          !Directory.EnumerateFiles(shared, $".kutu-upload-{cancelId}.*").Any(),
        "取消上传清理服务器上的临时数据");
    Check((await PostUpload("/_kutu/upload/session?name=oversize.bin&size=10737418241&modified=125", null, token))
          .StatusCode == HttpStatusCode.RequestEntityTooLarge, "10 GB 上限在创建会话时执行");

    if (Environment.GetEnvironmentVariable("KUTU_TEST_LARGE_UPLOAD") == "1")
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        const long largeSize = 2684354560;
        const string largeName = "synthetic-2.5GiB.bin";
        var sessionUrl = $"/_kutu/upload/session?name={largeName}&size={largeSize}&modified=126";
        using var created = await PostUpload(sessionUrl, null, token);
        created.EnsureSuccessStatusCode();
        using var largeSession = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var largeId = largeSession.RootElement.GetProperty("id").GetString();
        var chunk = new byte[ResumableUploadStore.ChunkBytes];
        using var expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (long offset = 0; offset < largeSize; offset += chunk.Length)
        {
            chunk[0] = unchecked((byte)(offset / chunk.Length));
            expected.AppendData(chunk);
            using var sent = await PostUpload($"/_kutu/upload/chunk?id={largeId}&offset={offset}", chunk, token);
            sent.EnsureSuccessStatusCode();
            if (offset == 12L * chunk.Length)
            {
                var checkpointOffset = offset + chunk.Length;
                using (var interrupted = new TcpClient())
                {
                    await interrupted.ConnectAsync(IPAddress.Loopback, port);
                    await using var connection = interrupted.GetStream();
                    var headers = Encoding.ASCII.GetBytes(
                        $"POST /_kutu/upload/chunk?id={largeId}&offset={checkpointOffset} HTTP/1.1\r\n" +
                        $"Host: 127.0.0.1:{port}\r\nContent-Length: {chunk.Length}\r\nX-Kutu-Upload-Token: {token}\r\n\r\n");
                    await connection.WriteAsync(headers);
                    await connection.WriteAsync(chunk.AsMemory(0, 64 * 1024));
                    var temporary = Path.Combine(shared, $".kutu-upload-{largeId}.tmp");
                    for (var attempt = 0; attempt < 50 && new FileInfo(temporary).Length <= checkpointOffset; attempt++)
                        await Task.Delay(20);
                    Check(new FileInfo(temporary).Length > checkpointOffset, "中断前接收端已写入一部分分块");
                    interrupted.Client.Shutdown(SocketShutdown.Both);
                }
                using var reconnect = await PostUpload(sessionUrl + "&id=" + largeId, null, token);
                using var checkpoint = JsonDocument.Parse(await reconnect.Content.ReadAsStringAsync());
                Check(checkpoint.RootElement.GetProperty("offset").GetInt64() == checkpointOffset,
                    "2.5 GiB 合成文件在约 4% 处断开 TCP，重连后恢复进度");
            }
        }
        using var finishLarge = await PostUpload($"/_kutu/upload/finish?id={largeId}", null, token);
        finishLarge.EnsureSuccessStatusCode();
        Console.WriteLine($"INFO: 2.5 GiB loopback upload {timer.Elapsed.TotalSeconds:F1}s, {2560 / timer.Elapsed.TotalSeconds:F1} MiB/s");
        using var uploadedLarge = File.OpenRead(Path.Combine(shared, largeName));
        Check(uploadedLarge.Length == largeSize && SHA256.HashData(uploadedLarge).SequenceEqual(expected.GetHashAndReset()),
            "2.5 GiB 合成上传完整，文件 SHA-256 匹配");
    }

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
    using var zipRelease = JsonDocument.Parse(JsonSerializer.Serialize(new
    {
        tag_name = "v0.2.0",
        assets = new object[]
        {
            new { name = "Kutu-win-x64.exe", size = 4,
                digest = "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("test"))),
                browser_download_url = "https://github.com/KelvinFanXian/Kutu/releases/download/v0.2.0/Kutu-win-x64.exe" },
            new { name = "Kutu-win-x64.zip", size = zipBytes.Length,
                digest = "sha256:" + Convert.ToHexString(SHA256.HashData(zipBytes)),
                browser_download_url = "https://github.com/KelvinFanXian/Kutu/releases/download/v0.2.0/Kutu-win-x64.zip" }
        }
    }));
    var compactUpdate = ReleaseUpdater.ParseRelease(zipRelease.RootElement, new Version(0, 1, 0));
    Check(compactUpdate is { IsZip: true } && compactUpdate.Size == zipBytes.Length,
        "GitHub 优先使用较小的 ZIP 更新包");
    using var compactClient = new HttpClient(new FixedResponseHandler(zipBytes));
    var compactExe = await new ReleaseUpdater(compactClient).DownloadAsync(compactUpdate!, destinationDirectory: updateFolder);
    Check(File.ReadAllText(compactExe) == "mirrored version", "GitHub ZIP 解包后可替换程序");
    using var dualClient = new HttpClient(new DualSourceHandler(zipBytes));
    var dualUpdater = new ReleaseUpdater(dualClient);
    var choice = await dualUpdater.CheckAsync(new Version(0, 1, 0));
    Check(choice is { Mirrors.Count: 2 } && choice.PreferredSource == "Gitee",
        "两处同版本更新包中直接优先选择 Gitee");
    var mirrorExe = await dualUpdater.DownloadBestAsync(choice!, destinationDirectory: updateFolder);
    Check(File.ReadAllText(mirrorExe) == "mirrored version", "校验并解包 Gitee ZIP 更新包");
    using var fallbackClient = new HttpClient(new DualSourceHandler(zipBytes, failGiteeDownload: true));
    var fallbackUpdater = new ReleaseUpdater(fallbackClient);
    var fallbackChoice = await fallbackUpdater.CheckAsync(new Version(0, 1, 0));
    Check(fallbackChoice?.PreferredSource == "Gitee", "Gitee 可发现时仍为首选来源");
    var fallbackExe = await fallbackUpdater.DownloadBestAsync(fallbackChoice!, destinationDirectory: updateFolder);
    Check(File.ReadAllText(fallbackExe) == "test", "首选源下载失败后自动回退 GitHub");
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

    if (Environment.GetEnvironmentVariable("KUTU_LIVE_UPDATE_TEST") == "1")
    {
        using var liveClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var liveUpdate = await new ReleaseUpdater(liveClient).CheckAsync(new Version(0, 1, 5));
        Check(liveUpdate?.Version >= new Version(0, 1, 7) && liveUpdate.Mirrors.Count >= 1,
            "v0.1.5 可发现最新已发布的更新包");
        if (Environment.GetEnvironmentVariable("KUTU_LIVE_GITHUB_TEST") == "1")
            Check(liveUpdate!.Mirrors.Any(mirror => mirror.Source == "GitHub" && mirror.IsZip),
                "最新 GitHub 更新包优先使用 ZIP");
        if (Environment.GetEnvironmentVariable("KUTU_LIVE_GITEE_TEST") == "1")
        {
            Check(liveUpdate!.Mirrors.Any(mirror => mirror.Source == "Gitee" && mirror.IsZip),
                "最新更新包可从 Gitee 发现");
            Check(liveUpdate.PreferredSource == "Gitee", "真实更新默认优先 Gitee");
        }
        if (Environment.GetEnvironmentVariable("KUTU_LIVE_GITEE_DOWNLOAD") == "1")
        {
            var giteeMirror = liveUpdate!.Mirrors.Single(mirror => mirror.Source == "Gitee");
            var giteeExe = await new ReleaseUpdater(liveClient).DownloadAsync(giteeMirror,
                destinationDirectory: Path.Combine(scratch, "live-gitee-update"));
            Check(new FileInfo(giteeExe).Length > 100_000_000,
                "Gitee 更新包真实下载、解包并通过 SHA-256 校验");
        }
        if (Environment.GetEnvironmentVariable("KUTU_LIVE_UPDATE_DOWNLOAD") == "1")
        {
            var downloaded = await new ReleaseUpdater(liveClient).DownloadBestAsync(liveUpdate!,
                destinationDirectory: Path.Combine(scratch, "live-update"));
            Check(new FileInfo(downloaded).Length > 100_000_000,
                "最新更新包真实下载、解包并通过 SHA-256 校验");
        }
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

async Task<HttpResponseMessage> PostUpload(string url, byte[]? body, string? token)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, url);
    if (body is not null) request.Content = new ByteArrayContent(body);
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

sealed class WeatherFallbackHandler : HttpMessageHandler
{
    private readonly TaskCompletionSource _backupStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _primaryFailed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host == "wttr.in")
        {
            _backupStarted.TrySetResult();
            await _primaryFailed.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"current_condition":[{"weatherCode":"116"}],"weather":[{"mintempC":"12","maxtempC":"19"}]}
                    """)
            };
        }
        if (request.RequestUri.Host == "geocoding-api.open-meteo.com")
        {
            await _backupStarted.Task.WaitAsync(cancellationToken);
            _primaryFailed.TrySetResult();
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
        throw new Exception("Unexpected weather URL: " + request.RequestUri);
    }
}

sealed class DualSourceHandler(byte[] zipBytes, bool failGiteeDownload = false,
    bool failGiteeMetadata = false) : HttpMessageHandler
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
            return Json(new { id = 42, tag_name = "v0.2.0", assets = new[] {
                new { name = "Kutu-win-x64.zip", browser_download_url = GiteeUrl },
                new { name = "Kutu-win-x64.zip.sha256", browser_download_url = ChecksumUrl }
            } });
        }
        if (url.EndsWith("/releases/42/attach_files", StringComparison.Ordinal))
            return Json(new[] {
                new { name = "Kutu-win-x64.zip", size = zipBytes.Length, browser_download_url = GiteeUrl },
                new { name = "Kutu-win-x64.zip.sha256", size = shaFile.Length, browser_download_url = ChecksumUrl }
            });
        if (url == ChecksumUrl) return Bytes(shaFile);
        if (url == GiteeUrl)
        {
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
