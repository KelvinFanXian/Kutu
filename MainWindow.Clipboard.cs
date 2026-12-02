using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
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
    private bool _clipboardCaptureQueued;
    private int _clipboardVisibleLimit = 100;
    private readonly DispatcherTimer _clipboardSearchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };

    private void InitializeClipboardHistory()
    {
        ClipboardEnabledCheckBox.IsChecked = _clipboardStore.Enabled;
        RefreshClipboardRows();
        _clipboardSearchTimer.Tick += (_, _) =>
        {
            _clipboardSearchTimer.Stop();
            RefreshClipboardRows();
        };
        _clipboardStore.SaveFailed += _ => Dispatcher.BeginInvoke(() =>
            ClipboardStatusText.Text = "剪贴历史保存失败，请检查磁盘空间或文件权限。");
        SourceInitialized += (_, _) =>
        {
            _clipboardSource = PresentationSource.FromVisual(this) as HwndSource;
            if (_clipboardSource is null) return;
            _clipboardSource.AddHook(ClipboardWindowHook);
            _clipboardHotkeyRegistered = RegisterHotKey(_clipboardSource.Handle, ClipboardHotkeyId, 0x0003, 0x56);
            ClipboardHotkeyText.Text = _clipboardHotkeyRegistered
                ? "按 Ctrl + Alt + V 可随时打开剪贴历史。"
                : "快捷键 Ctrl + Alt + V 已被其他程序占用，仍可从左侧菜单打开。";
            UpdateClipboardListener();
        };
        Closed += (_, _) =>
        {
            _clipboardSearchTimer.Stop();
            if (_clipboardSource is null) return;
            if (_clipboardListenerActive) RemoveClipboardFormatListener(_clipboardSource.Handle);
            if (_clipboardHotkeyRegistered) UnregisterHotKey(_clipboardSource.Handle, ClipboardHotkeyId);
            _clipboardSource.RemoveHook(ClipboardWindowHook);
        };
        Closing += (_, _) =>
        {
            try { _clipboardStore.FlushAsync().GetAwaiter().GetResult(); }
            catch (IOException) { /* The save failure is shown while the window is open. */ }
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
        {
            if (!_clipboardCaptureQueued)
            {
                _clipboardCaptureQueued = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _clipboardCaptureQueued = false;
                    CaptureClipboardText();
                }), DispatcherPriority.Background);
            }
        }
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
            var text = Clipboard.GetText(TextDataFormat.UnicodeText);
            if (text.Length > ClipboardHistoryStore.MaxTextLength)
            {
                ClipboardStatusText.Text = "这次文字超过 100 万字，未加入历史。";
                return;
            }
            if (_clipboardStore.Record(text) && ClipboardHistoryPage.Visibility == Visibility.Visible)
                RefreshClipboardRows();
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException)
        {
            ClipboardStatusText.Text = "这次复制未能记录；下一次复制仍会继续尝试。";
        }
    }

    private void ClipboardSearch_Changed(object sender, TextChangedEventArgs e)
    {
        _clipboardVisibleLimit = 100;
        _clipboardSearchTimer.Stop();
        _clipboardSearchTimer.Start();
    }

    private void LoadMoreClipboardRows_Click(object sender, RoutedEventArgs e)
    {
        var firstNew = _clipboardVisibleLimit;
        _clipboardVisibleLimit = Math.Min(ClipboardHistoryStore.MaxEntries, _clipboardVisibleLimit + 100);
        RefreshClipboardRows();
        if (ClipboardRows.Items.Count > firstNew) ClipboardRows.ScrollIntoView(ClipboardRows.Items[firstNew]);
    }

    private void RefreshClipboardRows()
    {
        if (ClipboardRows is null) return;
        var selectedId = (ClipboardRows.SelectedItem as ClipboardRow)?.Id;
        var matches = _clipboardStore.Search(ClipboardSearchBox?.Text, _clipboardVisibleLimit + 1);
        var rows = matches.Take(_clipboardVisibleLimit).Select(item => new ClipboardRow(
            item.Id,
            item.Text,
            item.Text[..Math.Min(item.Text.Length, 120)].Replace('\r', ' ').Replace('\n', ' ') +
                (item.Text.Length > 120 ? "…" : ""),
            item.CreatedUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"))).ToArray();
        ClipboardRows.ItemsSource = rows;
        ClipboardRows.SelectedItem = rows.FirstOrDefault(row => row.Id == selectedId) ?? rows.FirstOrDefault();
        ClipboardLoadMoreButton.Visibility = matches.Count > _clipboardVisibleLimit ? Visibility.Visible : Visibility.Collapsed;
        ClipboardCountText.Text = $"已保存 {_clipboardStore.Count} 条 · 当前显示 {rows.Length} 条";
        UpdateClipboardPreview();
    }

    private void CopyClipboardEntry_Click(object sender, RoutedEventArgs e)
    {
        if (ClipboardRows.SelectedItem is not ClipboardRow row) return;
        try { Clipboard.SetText(row.Text); ClipboardStatusText.Text = "已复制完整内容到剪贴板。"; }
        catch (ExternalException) { ClipboardStatusText.Text = "剪贴板暂时不可用，请稍后再试。"; }
    }

    private void DeleteSelectedClipboardEntry_Click(object sender, RoutedEventArgs e)
    {
        if (ClipboardRows.SelectedItem is not ClipboardRow row) return;
        var nextIndex = ClipboardRows.SelectedIndex;
        if (!_clipboardStore.Remove(row.Id)) return;
        RefreshClipboardRows();
        if (ClipboardRows.Items.Count > 0)
            ClipboardRows.SelectedIndex = Math.Min(nextIndex, ClipboardRows.Items.Count - 1);
        ClipboardStatusText.Text = "已删除这条记录。";
    }

    private void ClipboardRows_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateClipboardPreview();

    private void ClipboardRows_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || ClipboardRows.SelectedItem is null) return;
        CopyClipboardEntry_Click(sender, e);
        e.Handled = true;
    }

    private void ClipboardRows_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ClipboardRows.SelectedItem is not null) CopyClipboardEntry_Click(sender, e);
    }

    private void UpdateClipboardPreview()
    {
        if (ClipboardPreviewText is null) return;
        if (ClipboardRows.SelectedItem is not ClipboardRow row)
        {
            ClipboardPreviewText.Text = "选择左侧记录查看内容";
            ClipboardPreviewNotice.Text = "";
            ClipboardPreviewMeta.Text = "";
            ClipboardCopySelectedButton.IsEnabled = false;
            ClipboardDeleteSelectedButton.IsEnabled = false;
            return;
        }
        const int maxPreviewLength = 20_000;
        ClipboardPreviewText.Text = row.Text[..Math.Min(row.Text.Length, maxPreviewLength)];
        ClipboardPreviewNotice.Text = row.Text.Length > maxPreviewLength
            ? "仅预览前 2 万字；“复制全文”仍会复制完整内容。"
            : "";
        ClipboardPreviewMeta.Text = $"{row.Text.Length:N0} 字 · 复制于 {row.TimeLabel}";
        ClipboardCopySelectedButton.IsEnabled = true;
        ClipboardDeleteSelectedButton.IsEnabled = true;
    }

    private void ClearClipboardHistory_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "确定清空已保存的剪贴板历史吗？", "清空历史",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { _clipboardStore.Clear(); RefreshClipboardRows(); ClipboardStatusText.Text = "历史已清空。"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ClipboardStatusText.Text = $"清空失败：{ex.Message}"; }
    }

    private sealed record ClipboardRow(Guid Id, string Text, string Preview, string TimeLabel)
    {
        public override string ToString() => Preview;
    }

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
