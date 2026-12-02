using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kutu.Features.Updates;

internal sealed record AvailableUpdate(Version Version, Uri DownloadUrl, long Size, string Sha256,
    string Source = "GitHub", bool IsZip = false);

internal sealed record UpdateChoice(Version Version, IReadOnlyList<AvailableUpdate> Mirrors)
{
    internal string PreferredSource => Mirrors[0].Source;
}

internal sealed class ReleaseUpdater(HttpClient client)
{
    private const string ExeName = "Kutu-win-x64.exe";
    private const string ZipName = "Kutu-win-x64.zip";
    private static readonly Uri GithubLatest = new("https://api.github.com/repos/KelvinFanXian/Kutu/releases/latest");
    private static readonly Uri GiteeLatest = new("https://gitee.com/api/v5/repos/KelvinFan/kutu/releases/latest");
    private const long MaximumSize = 1024L * 1024 * 1024;

    internal async Task<UpdateChoice?> CheckAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        var checks = await Task.WhenAll(
            TryCheckAsync(() => CheckGithubAsync(currentVersion, cancellationToken), cancellationToken),
            TryCheckAsync(() => CheckGiteeAsync(currentVersion, cancellationToken), cancellationToken));
        var candidates = checks.Where(x => x.Update is not null).Select(x => x.Update!).ToArray();
        if (candidates.Length == 0)
        {
            if (checks.All(x => x.Error is not null))
                throw new InvalidOperationException("GitHub 和 Gitee 均无法连接，请检查网络后重试。");
            return null;
        }
        var newest = candidates.OrderByDescending(x => x.Version).First().Version;
        var sameVersion = candidates.Where(x => x.Version == newest).ToArray();
        if (sameVersion.Length == 1) return new UpdateChoice(newest, sameVersion);
        var probes = await Task.WhenAll(sameVersion.Select(x => ProbeAsync(x, cancellationToken)));
        return new UpdateChoice(newest, sameVersion.Zip(probes)
            .OrderBy(x => x.Second).Select(x => x.First).ToArray());
    }

    private static async Task<(AvailableUpdate? Update, Exception? Error)> TryCheckAsync(
        Func<Task<AvailableUpdate?>> check, CancellationToken cancellationToken)
    {
        try { return (await check(), null); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) { return (null, ex); }
    }

    private async Task<AvailableUpdate?> CheckGithubAsync(Version currentVersion, CancellationToken cancellationToken)
    {
        using var json = await ReadJsonAsync(GithubLatest, cancellationToken);
        return json is null ? null : ParseRelease(json.RootElement, currentVersion);
    }

    private async Task<AvailableUpdate?> CheckGiteeAsync(Version currentVersion, CancellationToken cancellationToken)
    {
        using var json = await ReadJsonAsync(GiteeLatest, cancellationToken);
        if (json is null || !ReadVersion(json.RootElement, currentVersion, out var version)) return null;
        var assets = GetAssets(json.RootElement);
        // Gitee's release response lists asset names and URLs, but the size lives in attach_files.
        if (json.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
        {
            var uri = new Uri($"https://gitee.com/api/v5/repos/KelvinFan/kutu/releases/{id.GetInt64()}/attach_files");
            using var attachments = await ReadJsonAsync(uri, cancellationToken);
            if (attachments is not null) assets = GetAssets(attachments.RootElement);
        }
        var package = FindAsset(assets, ZipName, "gitee.com", "/KelvinFan/kutu/");
        var checksum = FindAsset(assets, ZipName + ".sha256", "gitee.com", "/KelvinFan/kutu/");
        if (package is null || checksum is null || package.Value.Size > MaximumSize || checksum.Value.Size > 256)
            return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await client.GetAsync(checksum.Value.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > 256) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new byte[257];
        var count = 0;
        while (count < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count), timeout.Token);
            if (read == 0) break;
            count += read;
        }
        if (count > 256) return null;
        var checksumText = System.Text.Encoding.ASCII.GetString(buffer, 0, count).Trim();
        var digest = checksumText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!IsSha256(digest)) return null;
        return new AvailableUpdate(version, package.Value.Url, package.Value.Size, digest!, "Gitee", IsZip: true);
    }

    private async Task<JsonDocument?> ReadJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("Kutu-Updater/0.1");
        if (uri.Host == "api.github.com")
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
    }

    internal static AvailableUpdate? ParseRelease(JsonElement root, Version currentVersion)
    {
        if (!ReadVersion(root, currentVersion, out var version)) return null;
        var assets = GetAssets(root);
        // The ZIP is less than half the EXE size and contains the same single-file build.
        var zip = FindAsset(assets, ZipName, "github.com", "/KelvinFanXian/Kutu/releases/download/");
        if (zip is { Size: <= MaximumSize })
        {
            var zipNode = assets.First(x => x.TryGetProperty("name", out var name) && name.GetString() == ZipName);
            var zipDigest = zipNode.TryGetProperty("digest", out var zipDigestValue) ? zipDigestValue.GetString() : null;
            if (zipDigest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true &&
                IsSha256(zipDigest[7..]))
                return new AvailableUpdate(version, zip.Value.Url, zip.Value.Size, zipDigest[7..], "GitHub", IsZip: true);
        }
        var package = FindAsset(assets, ExeName, "github.com", "/KelvinFanXian/Kutu/releases/download/");
        if (package is null || package.Value.Size > MaximumSize) return null;
        var node = assets.First(x => x.TryGetProperty("name", out var name) && name.GetString() == ExeName);
        var digest = node.TryGetProperty("digest", out var value) ? value.GetString() : null;
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
            !IsSha256(digest[7..])) return null;
        return new AvailableUpdate(version, package.Value.Url, package.Value.Size, digest[7..]);
    }

    private static bool ReadVersion(JsonElement root, Version currentVersion, out Version version)
    {
        version = new Version(0, 0);
        if (!root.TryGetProperty("tag_name", out var tagNode) || tagNode.ValueKind != JsonValueKind.String) return false;
        if (!Version.TryParse(tagNode.GetString()?.TrimStart('v', 'V'), out var parsed) || parsed <= currentVersion)
            return false;
        version = parsed;
        return true;
    }

    private static JsonElement[] GetAssets(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root.EnumerateArray().Select(x => x.Clone()).ToArray();
        foreach (var name in new[] { "assets", "attach_files" })
            if (root.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array)
                return items.EnumerateArray().Select(x => x.Clone()).ToArray();
        return [];
    }

    private static (Uri Url, long Size)? FindAsset(JsonElement[] assets, string name, string host, string pathPrefix)
    {
        foreach (var asset in assets)
        {
            if (!asset.TryGetProperty("name", out var assetName) || assetName.GetString() != name ||
                !asset.TryGetProperty("size", out var sizeNode) || !sizeNode.TryGetInt64(out var size) || size <= 0 ||
                !asset.TryGetProperty("browser_download_url", out var urlNode) ||
                !Uri.TryCreate(urlNode.GetString(), UriKind.Absolute, out var url) ||
                url.Scheme != Uri.UriSchemeHttps || url.Host != host ||
                !url.AbsolutePath.StartsWith(pathPrefix, StringComparison.Ordinal)) continue;
            return (url, size);
        }
        return null;
    }

    private static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private async Task<double> ProbeAsync(AvailableUpdate update, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            using var request = new HttpRequestMessage(HttpMethod.Get, update.DownloadUrl);
            request.Headers.Range = new RangeHeaderValue(0, 65535);
            var watch = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[65536];
            var read = 0;
            while (read < buffer.Length)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(read), timeout.Token);
                if (count == 0) break;
                read += count;
            }
            return read > 0 ? watch.Elapsed.TotalMilliseconds : double.PositiveInfinity;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { return double.PositiveInfinity; }
    }

    internal async Task<string> DownloadBestAsync(UpdateChoice choice, Action<string>? sourceChanged = null,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default, string? destinationDirectory = null)
    {
        Exception? lastError = null;
        foreach (var mirror in choice.Mirrors)
        {
            sourceChanged?.Invoke(mirror.Source);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try { return await DownloadAsync(mirror, progress, cancellationToken, destinationDirectory); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (OperationCanceledException ex) { lastError = new TimeoutException("下载连接超过 60 秒没有传入数据。", ex); }
                catch (Exception ex) { lastError = ex; }
            }
        }
        throw new InvalidOperationException($"所有更新源均下载失败。最后一次错误：{lastError?.Message}", lastError);
    }

    internal async Task<string> DownloadAsync(AvailableUpdate update, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default, string? destinationDirectory = null)
    {
        var directory = destinationDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutu", "Updates");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"Kutu-{update.Version}-{Guid.NewGuid():N}" + (update.IsZip ? ".zip" : ".exe"));
        var executable = update.IsZip ? Path.ChangeExtension(path, ".exe") : path;
        try
        {
            using var idleTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            idleTimeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var response = await client.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, idleTimeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != update.Size)
                throw new InvalidDataException("更新包大小与发布信息不一致。");
            await using var input = await response.Content.ReadAsStreamAsync(idleTimeout.Token);
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, System.IO.FileShare.None, 1024 * 1024, true))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
                long total = 0;
                try
                {
                    int count;
                    while ((count = await input.ReadAsync(buffer, idleTimeout.Token)) != 0)
                    {
                        idleTimeout.CancelAfter(TimeSpan.FromSeconds(60));
                        total += count;
                        if (total > update.Size) throw new InvalidDataException("更新包超出预期大小。");
                        await output.WriteAsync(buffer.AsMemory(0, count), idleTimeout.Token);
                        hash.AppendData(buffer, 0, count);
                        progress?.Report((int)(total * 100 / update.Size));
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
                await output.FlushAsync(cancellationToken);
                if (total != update.Size ||
                    !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新包完整性校验失败。");
            }
            if (update.IsZip)
            {
                using (var archive = ZipFile.OpenRead(path))
                {
                    if (archive.Entries.Count != 1 || archive.Entries[0].FullName != "Kutu.exe" ||
                        archive.Entries[0].Length <= 0 || archive.Entries[0].Length > MaximumSize)
                        throw new InvalidDataException("更新压缩包内容不符合预期。");
                    await using var extracted = new FileStream(executable, FileMode.CreateNew, FileAccess.Write, System.IO.FileShare.None, 1024 * 1024, true);
                    await using var entry = archive.Entries[0].Open();
                    await entry.CopyToAsync(extracted, cancellationToken);
                }
                File.Delete(path);
            }
            progress?.Report(100);
            return executable;
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            if (update.IsZip && File.Exists(executable)) File.Delete(executable);
            throw;
        }
    }
}
