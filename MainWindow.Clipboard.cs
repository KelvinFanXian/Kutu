using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Kutu.Features.ClipboardHistory;

namespace Kutu;

public partial class MainWindow
{
    private const int ClipboardUpdateMessage = 0x031D;
    private const int HotkeyMessage = 0x0312;
    private const int ClipboardHotkeyId = 0x4B54;
    private readonly ClipboardHistoryStore _clipboardStore = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutu", "clipboard-history.json"));
    private HwndSource? _clipboardSource;
    private bool _clipboardListenerActive;
    private bool _clipboardHotkeyRegistered;

    private void InitializeClipboardHistory()
    {
        ClipboardEnabledCheckBox.IsChecked = _clipboardStore.Enabled;
        RefreshClipboardRows();
        SourceInitialized += (_, _) =>
        {
            _clipboardSource = PresentationSource.FromVisual(this) as HwndSource;
            if (_clipboardSource is null) return;
            _clipboardSource.AddHook(ClipboardWindowHook);
            _clipboardHotkeyRegistered = RegisterHotKey(_clipboardSource.Handle, ClipboardHotkeyId, 0x0003, 0x56);
            ClipboardHotkeyText.Text = _clipboardHotkeyRegistered
                ? "按 Ctrl + Alt + V 可随时打开剪贴板历史。"
                : "快捷键 Ctrl + Alt + V 已被其他程序占用，仍可从左侧菜单打开。";
            UpdateClipboardListener();
        };
        Closed += (_, _) =>
        {
            if (_clipboardSource is null) return;
            if (_clipboardListenerActive) RemoveClipboardFormatListener(_clipboardSource.Handle);
            if (_clipboardHotkeyRegistered) UnregisterHotKey(_clipboardSource.Handle, ClipboardHotkeyId);
            _clipboardSource.RemoveHook(ClipboardWindowHook);
        };
    }

    private void ClipboardHistoryNav_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(KutuPage.ClipboardHistory);
        RefreshClipboardRows();
    }

    private void ClipboardEnabled_Changed(object sender, RoutedEventArgs e)
    {
        try
        {
            _clipboardStore.SetEnabled(ClipboardEnabledCheckBox.IsChecked == true);
            UpdateClipboardListener();
            ClipboardStatusText.Text = _clipboardStore.Enabled ? "已开始记录新复制的纯文本。" : "已停止记录；已有历史仍可查看。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ClipboardEnabledCheckBox.Checked -= ClipboardEnabled_Changed;
            ClipboardEnabledCheckBox.Unchecked -= ClipboardEnabled_Changed;
            ClipboardEnabledCheckBox.IsChecked = _clipboardStore.Enabled;
            ClipboardEnabledCheckBox.Checked += ClipboardEnabled_Changed;
            ClipboardEnabledCheckBox.Unchecked += ClipboardEnabled_Changed;
            ClipboardStatusText.Text = $"保存设置失败：{ex.Message}";
        }
    }

    private void UpdateClipboardListener()
    {
        if (_clipboardSource is null) return;
        if (_clipboardStore.Enabled && !_clipboardListenerActive)
        {
            _clipboardListenerActive = AddClipboardFormatListener(_clipboardSource.Handle);
            if (!_clipboardListenerActive) ClipboardStatusText.Text = "无法监听剪贴板，请关闭再开启记录重试。";
        }
        else if (!_clipboardStore.Enabled && _clipboardListenerActive)
        {
            RemoveClipboardFormatListener(_clipboardSource.Handle);
            _clipboardListenerActive = false;
        }
    }

    private IntPtr ClipboardWindowHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == ClipboardUpdateMessage && _clipboardStore.Enabled)
            Dispatcher.BeginInvoke(CaptureClipboardText);
        else if (message == HotkeyMessage && wParam.ToInt32() == ClipboardHotkeyId)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            ShowPage(KutuPage.ClipboardHistory);
            RefreshClipboardRows();
            ClipboardSearchBox.Focus();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void CaptureClipboardText()
    {
        try
        {
            if (!Clipboard.ContainsText(TextDataFormat.UnicodeText)) return;
            if (_clipboardStore.Record(Clipboard.GetText(TextDataFormat.UnicodeText))) RefreshClipboardRows();
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException)
        {
            ClipboardStatusText.Text = "这次复制未能记录；下一次复制仍会继续尝试。";
        }
    }

    private void ClipboardSearch_Changed(object sender, TextChangedEventArgs e) => RefreshClipboardRows();

    private void RefreshClipboardRows()
    {
        if (ClipboardRows is null) return;
        var rows = _clipboardStore.Search(ClipboardSearchBox?.Text).Select(item => new ClipboardRow(
            item.Text,
            item.Text.Length > 300 ? item.Text[..300] + "…" : item.Text,
            item.CreatedUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"))).ToArray();
        ClipboardRows.ItemsSource = rows;
        ClipboardCountText.Text = $"已保存 {_clipboardStore.Count} 条 · 当前显示 {rows.Length} 条（最多显示前 100 条，可搜索全部）";
    }

    private void CopyClipboardEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text }) return;
        try { Clipboard.SetText(text); ClipboardStatusText.Text = "已复制到剪贴板。"; }
        catch (ExternalException) { ClipboardStatusText.Text = "剪贴板暂时不可用，请稍后再试。"; }
    }

    private void ClearClipboardHistory_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "确定清空已保存的剪贴板历史吗？", "清空历史",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { _clipboardStore.Clear(); RefreshClipboardRows(); ClipboardStatusText.Text = "历史已清空。"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ClipboardStatusText.Text = $"清空失败：{ex.Message}"; }
    }

    private sealed record ClipboardRow(string Text, string Preview, string TimeLabel);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
