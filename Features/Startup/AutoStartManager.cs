using System.IO;
using Microsoft.Win32;

namespace Kutu.Features.Startup;

internal static class AutoStartManager
{
    private const string AppKeyPath = @"Software\Kutu";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string PreferenceName = "AutoStartEnabled";
    private const string RunName = "Kutu";

    // A missing preference means this is the first launch of an installed version.
    internal static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AppKeyPath);
        return key?.GetValue(PreferenceName) is not int value || value != 0;
    }

    internal static void Sync(string executablePath) => Apply(IsEnabled(), executablePath, savePreference: false);

    internal static void SetEnabled(bool enabled, string executablePath) =>
        Apply(enabled, executablePath, savePreference: true);

    internal static string BuildRunCommand(string executablePath)
    {
        if (!Path.GetFileName(executablePath).Equals("Kutu.exe", StringComparison.OrdinalIgnoreCase) ||
            !Path.IsPathFullyQualified(executablePath) || !File.Exists(executablePath))
            throw new ArgumentException("找不到已安装的 Kutu.exe。", nameof(executablePath));
        return $"\"{Path.GetFullPath(executablePath)}\"";
    }

    private static void Apply(bool enabled, string executablePath, bool savePreference)
    {
        using var runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new IOException("无法打开 Windows 登录启动项。");
        if (enabled) runKey.SetValue(RunName, BuildRunCommand(executablePath), RegistryValueKind.String);
        else runKey.DeleteValue(RunName, throwOnMissingValue: false);

        if (!savePreference) return;
        using var appKey = Registry.CurrentUser.CreateSubKey(AppKeyPath, writable: true)
            ?? throw new IOException("无法保存开机自启设置。");
        appKey.SetValue(PreferenceName, enabled ? 1 : 0, RegistryValueKind.DWord);
    }
}
