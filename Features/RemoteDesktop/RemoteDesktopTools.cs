using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;

namespace Kutu.Features.RemoteDesktop;

internal sealed record RemoteDesktopStatus(string Edition, bool? HostSupported, bool? Enabled, int Port, bool Listening);

internal static class RemoteDesktopTools
{
    private const string TerminalServerKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    private const string RdpTcpKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";

    internal static async Task<RemoteDesktopStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        var editionId = ReadValue(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID") as string;
        var supported = SupportsHosting(editionId);
        var enabledValue = ReadValue(TerminalServerKey, "fDenyTSConnections");
        bool? enabled = enabledValue is int value ? value == 0 : null;
        var portValue = ReadValue(RdpTcpKey, "PortNumber");
        var port = portValue is int configuredPort and > 0 and <= 65535 ? configuredPort : 3389;
        var listening = await CanConnectLocallyAsync(port, cancellationToken);
        return new RemoteDesktopStatus(DescribeEdition(editionId), supported, enabled, port, listening);
    }

    internal static bool? SupportsHosting(string? editionId)
    {
        if (string.IsNullOrWhiteSpace(editionId)) return null;
        if (editionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase)) return false;
        if (editionId.StartsWith("Professional", StringComparison.OrdinalIgnoreCase) ||
            editionId.StartsWith("Enterprise", StringComparison.OrdinalIgnoreCase) ||
            editionId.StartsWith("Education", StringComparison.OrdinalIgnoreCase) ||
            editionId.StartsWith("Server", StringComparison.OrdinalIgnoreCase)) return true;
        return null;
    }

    internal static string? NormalizeTarget(string? input)
    {
        var target = input?.Trim();
        if (string.IsNullOrWhiteSpace(target) || target.Length > 253 ||
            target.Any(char.IsWhiteSpace) || target.IndexOfAny(['/', '\\', '@', '?', '#']) >= 0) return null;
        var colon = target.LastIndexOf(':');
        if (colon >= 0)
        {
            if (colon != target.IndexOf(':') || !int.TryParse(target[(colon + 1)..], out var port) ||
                port is < 1 or > 65535) return null;
            var host = target[..colon];
            return IsValidHost(host) ? $"{host}:{port}" : null;
        }
        return IsValidHost(target) ? target : null;
    }

    internal static string BuildConnectionFile(string target) =>
        $"full address:s:{target}\r\nenablecredsspsupport:i:1\r\n";

    internal static string FormatAddress(IPAddress ip, int port) =>
        port == 3389 ? ip.ToString() : $"{ip}:{port}";

    internal static string? GetHostAction(RemoteDesktopStatus? status)
    {
        if (status is null) return "尚未确认本机远程桌面状态，请查看上方检查结果。";
        if (status.HostSupported == false) return "这台电脑的 Windows 版本不支持被控端，请换用支持远程桌面的版本。";
        if (status.Enabled == false) return "这台电脑尚未开启远程桌面，请点击上方按钮打开 Windows 设置。";
        if (status.Enabled is null) return "无法确认远程桌面是否开启，请查看上方的 Windows 设置。";
        if (!status.Listening) return "本机远程桌面端口未响应，请查看上方检查结果。";
        return null;
    }

    internal static string? LoadLastTarget(string settingsDirectory)
    {
        try { return NormalizeTarget(File.ReadAllText(Path.Combine(settingsDirectory, "last-remote-target.txt"))); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static void SaveLastTarget(string settingsDirectory, string target)
    {
        Directory.CreateDirectory(settingsDirectory);
        File.WriteAllText(Path.Combine(settingsDirectory, "last-remote-target.txt"), target);
    }

    internal static void OpenSettings() => Process.Start(new ProcessStartInfo("ms-settings:remotedesktop")
    { UseShellExecute = true });

    internal static void OpenClient(string target)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "mstsc.exe"))
        { UseShellExecute = true };
        start.ArgumentList.Add("/v:" + target);
        Process.Start(start);
    }

    private static object? ReadValue(string key, string name)
    {
        try { using var registry = Registry.LocalMachine.OpenSubKey(key); return registry?.GetValue(name); }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.Security.SecurityException) { return null; }
    }

    private static async Task<bool> CanConnectLocallyAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(1));
        try { await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token); return true; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (SocketException) { return false; }
        catch (OperationCanceledException) { return false; }
    }

    private static bool IsValidHost(string host) =>
        IPAddress.TryParse(host, out var ip) ? ip.AddressFamily == AddressFamily.InterNetwork :
        Uri.CheckHostName(host) == UriHostNameType.Dns && host.All(c =>
            char.IsLetterOrDigit(c) || c is '.' or '-');

    private static string DescribeEdition(string? editionId) => editionId switch
    {
        null => "未知版本",
        var id when id.StartsWith("Core", StringComparison.OrdinalIgnoreCase) => "家庭版",
        var id when id.StartsWith("Professional", StringComparison.OrdinalIgnoreCase) => "专业版",
        var id when id.StartsWith("Enterprise", StringComparison.OrdinalIgnoreCase) => "企业版",
        var id when id.StartsWith("Education", StringComparison.OrdinalIgnoreCase) => "教育版",
        _ => editionId
    };
}
