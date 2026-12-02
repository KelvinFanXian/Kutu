using System.IO;
using System.Security;
using System.Windows;
using Kutu.Features.Startup;

namespace Kutu;

public partial class MainWindow
{
    private bool _autoStartReady;

    private void InitializeAutoStart()
    {
        try
        {
            AutoStartCheckBox.IsChecked = AutoStartManager.IsEnabled();
            AutoStartManager.Sync(Environment.ProcessPath ?? "");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or SecurityException)
        {
            AutoStartStatusText.Text = $"设置开机自启失败：{ex.Message}";
        }
        finally { _autoStartReady = true; }
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (!_autoStartReady) return;
        var enabled = AutoStartCheckBox.IsChecked == true;
        try
        {
            AutoStartManager.SetEnabled(enabled, Environment.ProcessPath ?? "");
            AutoStartStatusText.Text = enabled ? "下次登录 Windows 时自动打开。" : "已关闭开机自启。";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or SecurityException)
        {
            _autoStartReady = false;
            AutoStartCheckBox.IsChecked = AutoStartManager.IsEnabled();
            _autoStartReady = true;
            AutoStartStatusText.Text = $"设置失败：{ex.Message}";
        }
    }
}
