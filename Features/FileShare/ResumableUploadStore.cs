using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kutu.Features.FileShare;

internal sealed record UploadFailure(DateTime TimeUtc, string Stage, long Received, long Expected, string Error);
internal sealed record UploadState(string Id, string Name, long Size, long Modified, long Offset, bool Complete,
    UploadFailure? LastFailure = null, UploadFailure? LastClientFailure = null);

internal sealed class UploadProblem(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

internal sealed class ResumableUploadStore
{
    public const int ChunkBytes = 8 * 1024 * 1024;
    private static readonly Regex IdPattern = new("^[0-9a-f]{32}$", RegexOptions.Compiled);
    // Same upload uses the same lock, without keeping a lock object for every upload ID.
    private readonly SemaphoreSlim[] _gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public static bool ValidId(string? id) => id is not null && IdPattern.IsMatch(id);
    private SemaphoreSlim GateFor(string id) => _gates[(StringComparer.Ordinal.GetHashCode(id) & int.MaxValue) % _gates.Length];

    public async Task<UploadState> StartAsync(string directory, string name, long size, long modified,
        string? id, CancellationToken cancellationToken)
    {
        if (size < 0 || size > ShareServer.MaxUploadBytes || modified < 0)
            throw new UploadProblem(413, "文件大小或修改时间无效。");
        if (id is not null && !ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        id ??= Guid.NewGuid().ToString("N");
        var metadata = MetadataPath(directory, id);
        if (!File.Exists(metadata)) CleanupExpired(directory);
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var temporary = TemporaryPath(directory, id);
            if (File.Exists(metadata))
            {
                var existing = ReadState(metadata);
                if (existing.Id != id || existing.Name != name || existing.Size != size || existing.Modified != modified)
                    throw new UploadProblem(409, "续传记录与所选文件不一致，请重新选择原文件。");
                var destination = Path.Combine(directory, name);
                if (existing.Complete)
                {
                    if (File.Exists(destination) && new FileInfo(destination).Length == size) return existing;
                    throw new UploadProblem(409, "已完成的文件不在目标文件夹中，请刷新页面。");
                }
                if (!File.Exists(temporary))
                {
                    if (existing.Offset == size && File.Exists(destination) && new FileInfo(destination).Length == size)
                    {
                        var complete = existing with { Complete = true };
                        SaveState(metadata, complete);
                        return complete;
                    }
                    throw new UploadProblem(409, "未找到未完成的上传数据，请重新开始上传。");
                }
                if (File.Exists(destination)) throw new UploadProblem(409, "同名文件已存在，不会覆盖。");
                AssertRegularFile(temporary);
                using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.Write, System.IO.FileShare.None))
                {
                    if (stream.Length < existing.Offset)
                        throw new UploadProblem(409, "续传数据不完整，请重新开始上传。");
                    if (stream.Length != existing.Offset) stream.SetLength(existing.Offset);
                }
                return existing;
            }
            if (File.Exists(temporary)) throw new UploadProblem(409, "续传标识已占用，请重新选择文件。");
            if (File.Exists(Path.Combine(directory, name)) || Directory.Exists(Path.Combine(directory, name)))
                throw new UploadProblem(409, "同名文件已存在，不会覆盖。");
            using (new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, System.IO.FileShare.None)) { }
            var created = new UploadState(id, name, size, modified, 0, false);
            SaveState(metadata, created);
            return created;
        }
        finally { gate.Release(); }
    }

    public async Task<UploadState> AppendAsync(string directory, string id, long offset, long length,
        Stream requestBody, CancellationToken cancellationToken)
    {
        if (!ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        if (length is <= 0 or > ChunkBytes) throw new UploadProblem(413, "上传分块超过 8 MB 上限。");
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var metadata = MetadataPath(directory, id);
            var state = ReadState(metadata);
            if (state.Complete || offset != state.Offset)
                throw new UploadProblem(412, "上传位置已变化，请重新获取续传位置。");
            if (length > state.Size - state.Offset)
                throw new UploadProblem(400, "分块超过文件剩余大小。");
            var temporary = TemporaryPath(directory, id);
            if (!File.Exists(temporary)) throw new UploadProblem(409, "未找到未完成的上传数据。");
            AssertRegularFile(temporary);
            var stage = "disk";
            long received = 0;
            try
            {
                await using var output = new FileStream(temporary, FileMode.Open, FileAccess.Write, System.IO.FileShare.None,
                    64 * 1024, FileOptions.Asynchronous);
                if (output.Length < state.Offset) throw new UploadProblem(409, "续传数据不完整。");
                if (output.Length != state.Offset) output.SetLength(state.Offset);
                output.Position = state.Offset;
                var buffer = new byte[64 * 1024];
                long remaining = length;
                while (remaining > 0)
                {
                    stage = "request";
                    var read = await requestBody.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                        cancellationToken);
                    if (read == 0) throw new UploadProblem(400, "上传分块没有完整到达，请重试。");
                    stage = "disk";
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;
                    remaining -= read;
                }
                await output.FlushAsync(cancellationToken);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or UploadProblem)
            {
                var cause = error.GetBaseException();
                var failure = new UploadFailure(DateTime.UtcNow, stage, received, length,
                    $"{error.GetType().Name}/{cause.GetType().Name} (0x{cause.HResult:X8})");
                try { SaveState(metadata, state with { LastFailure = failure }); }
                catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException or UploadProblem) { }
                throw;
            }
            var next = state with { Offset = state.Offset + length, LastFailure = null, LastClientFailure = null };
            SaveState(metadata, next);
            return next;
        }
        finally { gate.Release(); }
    }

    public async Task RecordFailureAsync(string directory, string id, long offset, UploadFailure failure,
        bool fromClient, CancellationToken cancellationToken)
    {
        if (!ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var metadata = MetadataPath(directory, id);
            var state = ReadState(metadata);
            if (state.Offset != offset || state.Complete) return;
            SaveState(metadata, fromClient
                ? state with { LastClientFailure = failure }
                : state with { LastFailure = failure });
        }
        finally { gate.Release(); }
    }

    public async Task VerifyResumeSampleAsync(string directory, string id, long offset, byte[] sample,
        CancellationToken cancellationToken)
    {
        if (!ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var state = ReadState(MetadataPath(directory, id));
            if (state.Complete || offset < 0 || offset > state.Offset - sample.Length)
                throw new UploadProblem(412, "续传进度已变化，请重新获取。");
            var path = TemporaryPath(directory, id);
            AssertRegularFile(path);
            await using var saved = new FileStream(path, FileMode.Open, FileAccess.Read, System.IO.FileShare.Read,
                16 * 1024, FileOptions.Asynchronous);
            saved.Position = offset;
            var received = new byte[sample.Length];
            await saved.ReadExactlyAsync(received, cancellationToken);
            if (!sample.AsSpan().SequenceEqual(received))
                throw new UploadProblem(409, "所选文件的内容与已保存部分不同，请选回原文件。");
        }
        finally { gate.Release(); }
    }

    public async Task<UploadState> FinishAsync(string directory, string id, CancellationToken cancellationToken)
    {
        if (!ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var metadata = MetadataPath(directory, id);
            var state = ReadState(metadata);
            if (state.Complete) return state;
            if (state.Offset != state.Size) throw new UploadProblem(409, "文件尚未上传完整。");
            var temporary = TemporaryPath(directory, id);
            var destination = Path.Combine(directory, state.Name);
            if (!File.Exists(temporary) || new FileInfo(temporary).Length != state.Size)
                throw new UploadProblem(409, "续传数据不完整。");
            AssertRegularFile(temporary);
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new UploadProblem(409, "同名文件已存在，不会覆盖。");
            File.Move(temporary, destination, overwrite: false);
            var complete = state with { Complete = true };
            SaveState(metadata, complete);
            return complete;
        }
        finally { gate.Release(); }
    }

    public async Task CancelAsync(string directory, string id, CancellationToken cancellationToken)
    {
        if (!ValidId(id)) throw new UploadProblem(400, "续传标识无效。");
        var gate = GateFor(id);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var metadata = MetadataPath(directory, id);
            if (!File.Exists(metadata)) return;
            var state = ReadState(metadata);
            var temporary = TemporaryPath(directory, id);
            if (!state.Complete && File.Exists(temporary)) File.Delete(temporary);
            File.Delete(metadata);
        }
        finally { gate.Release(); }
    }

    private static UploadState ReadState(string path)
    {
        try
        {
            AssertRegularFile(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
            var state = JsonSerializer.Deserialize<UploadState>(stream);
            if (state is not null && ValidId(state.Id) && state.Offset >= 0 && state.Offset <= state.Size &&
                state.Size <= ShareServer.MaxUploadBytes && ShareServer.ValidFileName(state.Name))
                return state;
        }
        catch (JsonException) { }
        catch (FileNotFoundException) { }
        throw new UploadProblem(409, "续传记录无效，请重新选择文件。");
    }

    private static void SaveState(string path, UploadState state)
    {
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, System.IO.FileShare.None))
                JsonSerializer.Serialize(stream, state);
            // Windows can temporarily deny replacement while another program reads the metadata.
            int[] delays = [20, 50, 100, 200];
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(staging, path, overwrite: true);
                    break;
                }
                catch (Exception error) when (error is UnauthorizedAccessException ||
                                              error is IOException && (error.HResult & 0xFFFF) is 32 or 33)
                {
                    if (attempt == delays.Length)
                        throw new UploadProblem(503, "续传记录暂时无法保存，正在重试。");
                    Thread.Sleep(delays[attempt]);
                }
            }
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }

    private static string MetadataPath(string directory, string id) => Path.Combine(directory, $".kutu-upload-{id}.json");
    private static string TemporaryPath(string directory, string id) => Path.Combine(directory, $".kutu-upload-{id}.tmp");

    private static void AssertRegularFile(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new UploadProblem(403, "续传文件路径不可访问。");
    }

    private void CleanupExpired(string directory)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        foreach (var metadata in Directory.EnumerateFiles(directory, ".kutu-upload-*.json"))
        {
            var name = Path.GetFileName(metadata);
            if (!name.StartsWith(".kutu-upload-", StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.Ordinal)) continue;
            var id = name[13..^5];
            if (!ValidId(id) || File.GetLastWriteTimeUtc(metadata) >= cutoff) continue;
            var gate = GateFor(id);
            if (!gate.Wait(0)) continue;
            try
            {
                if (!File.Exists(metadata) || File.GetLastWriteTimeUtc(metadata) >= cutoff) continue;
                var temporary = TemporaryPath(directory, id);
                if (File.Exists(temporary)) File.Delete(temporary);
                File.Delete(metadata);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { gate.Release(); }
        }
    }
}
