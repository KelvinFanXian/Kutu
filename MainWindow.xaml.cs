using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Kutu.Features.FileShare;
using Kutu.Features.Updates;
using Kutu.Features.RemoteDesktop;
using System.Diagnostics;

namespace Kutu;

public partial class MainWindow : Window
{
    private enum KutuPage { FileShare, RemoteDesktop, ClipboardHistory, SharedSnippets, Notebook }
    private ShareServer? _server;
    private string? _folder;
    private bool _busy;
    private Task _shareTransition = Task.CompletedTask;
    private static readonly HttpClient UpdateClient = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly ReleaseUpdater _updater = new(UpdateClient);
    private UpdateChoice? _availableUpdate;
    private bool _checkingUpdate;
    private bool _installingUpdate;
    private int _remotePort = 3389;
    private bool _checkingRemoteStatus;
    private RemoteDesktopStatus? _remoteStatus;
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutu");

    public MainWindow(string? resumeFolder = null)
    {
        InitializeComponent();
        ShowPage(KutuPage.FileShare);
        Closed += (_, _) => _server?.Dispose();
        InitializeClipboardHistory();
        InitializeSharedSnippets();
        InitializeNotebook();
        VersionText.Text = $"v{GetCurrentVersion().ToString(3)}";
        InitializeAutoStart();
        RemoteTargetInput.Text = RemoteDesktopTools.LoadLastTarget(SettingsDirectory) ?? "";
        var resumeShare = resumeFolder is not null && Path.IsPathFullyQualified(resumeFolder);
        _folder = resumeShare ? resumeFolder : ShareFolderPreference.Load(SettingsDirectory);
        if (_folder is not null)
        {
            FolderText.Text = _folder;
            StatusText.Text = Directory.Exists(_folder)
                ? "已保留上次的文件夹。可以直接开始分享。"
                : "上次的文件夹暂时不可用。连接磁盘后可重试，或重新选择。";
            SetBusy(false);
        }
        Loaded += async (_, _) =>
        {
            if (resumeShare)
            {
                resumeShare = false;
                await (_shareTransition = StartSharingAsync(restoring: true));
            }
            RefreshRemoteAddresses();
            await RefreshRemoteStatusAsync();
            await CheckForUpdateAsync(silent: true);
        };
    }

    private void FileShareNav_Click(object sender, RoutedEventArgs e) => ShowPage(KutuPage.FileShare);

    private async void RemoteDesktopNav_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(KutuPage.RemoteDesktop);
        RefreshRemoteAddresses();
        await RefreshRemoteStatusAsync();
    }

    private void ShowPage(KutuPage page)
    {
        FileSharePage.Visibility = page == KutuPage.FileShare ? Visibility.Visible : Visibility.Collapsed;
        RemoteDesktopPage.Visibility = page == KutuPage.RemoteDesktop ? Visibility.Visible : Visibility.Collapsed;
        ClipboardHistoryPage.Visibility = page == KutuPage.ClipboardHistory ? Visibility.Visible : Visibility.Collapsed;
        SharedSnippetsPage.Visibility = page == KutuPage.SharedSnippets ? Visibility.Visible : Visibility.Collapsed;
        NotebookPage.Visibility = page == KutuPage.Notebook ? Visibility.Visible : Visibility.Collapsed;
        if (page != KutuPage.Notebook) NotebookToast.Visibility = Visibility.Collapsed;
        SetNavSelection(FileShareNavButton, page == KutuPage.FileShare);
        SetNavSelection(RemoteDesktopNavButton, page == KutuPage.RemoteDesktop);
        SetNavSelection(ClipboardHistoryNavButton, page == KutuPage.ClipboardHistory);
        SetNavSelection(SharedSnippetsNavButton, page == KutuPage.SharedSnippets);
        SetNavSelection(NotebookNavButton, page == KutuPage.Notebook);
    }

    private static void SetNavSelection(Button button, bool selected)
    {
        button.Background = selected ? new SolidColorBrush(Color.FromRgb(232, 238, 250)) : Brushes.Transparent;
        button.Foreground = selected ? new SolidColorBrush(Color.FromRgb(35, 66, 117)) :
            new SolidColorBrush(Color.FromRgb(71, 85, 105));
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择要分享的文件夹", Multiselect = false };
        if (Directory.Exists(_folder)) dialog.InitialDirectory = _folder!;
        if (dialog.ShowDialog(this) != true) return;
        _folder = dialog.FolderName;
        FolderText.Text = _folder;
        StatusText.Text = "文件夹已选择。点击“开始分享”。";
        try { ShareFolderPreference.Save(SettingsDirectory, _folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { StatusText.Text = "可以开始分享，但暂时无法记住此文件夹。"; }
        StartButton.IsEnabled = _server is null && !_busy;
    }

    private async void Start_Click(object sender, RoutedEventArgs e) => await (_shareTransition = StartSharingAsync());

    private async Task StartSharingAsync(bool restoring = false)
    {
        if (_folder is null || !Directory.Exists(_folder))
        {
            StatusText.Text = "文件夹暂时不可用。连接磁盘后可重试，或重新选择。";
            return;
        }

        SetBusy(true);
        var server = new ShareServer(_folder);
        try
        {
            await server.StartAsync();
            _server = server;
            StatusText.Text = restoring ? $"更新后已恢复分享：{_folder}" : $"正在分享：{_folder}";
            RefreshAddresses();
        }
        catch (Exception ex)
        {
            server.Dispose();
            var socketError = ex.GetBaseException() as SocketException;
            StatusText.Text = socketError?.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => "启动失败：端口 1234 已被其他程序使用。请先关闭占用该端口的程序。",
                SocketError.AccessDenied => "启动失败：系统阻止了网络监听。请检查安全软件和网络权限。",
                _ => $"启动失败：{ex.Message}"
            };
        }
        finally { SetBusy(false); }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) => await (_shareTransition = StopSharingAsync());

    private async Task StopSharingAsync()
    {
        if (_server is null) return;
        SetBusy(true);
        var server = _server;
        _server = null;
        string? stopError = null;
        try { await server.StopAsync(); }
        catch (Exception ex) { stopError = ex.Message; }
        finally
        {
            server.Dispose();
            AddressPicker.ItemsSource = null;
            UrlText.Text = "开始分享后显示地址";
            CopyStatusText.Text = "";
            StatusText.Text = stopError is null ? "分享已停止。" : $"停止时发生错误：{stopError}";
            SetBusy(false);
        }
    }

    private void CopyAddress_Click(object sender, RoutedEventArgs e)
    {
        RefreshAddresses();
        if (_server is null || AddressPicker.SelectedItem is not LocalAddress address)
        {
            CopyStatusText.Text = "未找到可用的局域网 IPv4 地址。请连接 Wi-Fi 或网线后再试。";
            return;
        }
        var url = address.HttpOrigin(_server.Port) + "/";
        try
        {
            Clipboard.SetText(url);
            UrlText.Text = url;
            CopyStatusText.Text = "已复制当前地址，可以发给朋友。";
        }
        catch (Exception ex)
        {
            CopyStatusText.Text = $"剪贴板暂时不可用：{ex.Message}。可手动复制上方地址。";
        }
    }

    private void AddressPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_server is not null && AddressPicker.SelectedItem is LocalAddress address)
            UrlText.Text = address.HttpOrigin(_server.Port) + "/";
    }

    private async void CopyRemoteCommand_Click(object sender, RoutedEventArgs e)
    {
        RefreshRemoteAddresses();
        if (RemoteAddressPicker.SelectedItem is not LocalAddress address)
        {
            RemoteGuide.Visibility = Visibility.Collapsed;
            RemoteCopyStatusText.Text = "未找到可用的局域网 IPv4 地址。请连接 Wi-Fi 或网线后再试。";
            return;
        }

        await RefreshRemoteStatusAsync();
        var hostAction = RemoteDesktopTools.GetHostAction(_remoteStatus);
        RemoteGuideActionText.Text = hostAction ?? "";
        RemoteGuideActionText.Visibility = hostAction is null ? Visibility.Collapsed : Visibility.Visible;

        var command = RemoteDesktopTools.BuildRunCommand(address.Ip, _remotePort);
        try
        {
            Clipboard.SetText(command);
            RemoteAddressText.Text = command;
            RemoteCopyStatusText.Text = "连接命令已复制。";
            RemoteGuide.Visibility = Visibility.Visible;
            RemoteGuide.BringIntoView();
        }
        catch (Exception ex)
        {
            RemoteGuide.Visibility = Visibility.Collapsed;
            RemoteCopyStatusText.Text = $"剪贴板暂时不可用：{ex.Message}。可手动复制上方地址。";
        }
    }

    private void RemoteAddressPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RemoteAddressPicker.SelectedItem is LocalAddress address)
            RemoteAddressText.Text = RemoteDesktopTools.BuildRunCommand(address.Ip, _remotePort);
    }

    private void RefreshRemoteAddresses()
    {
        var previous = (RemoteAddressPicker.SelectedItem as LocalAddress)?.Ip;
        var addresses = NetworkAddresses.GetCurrent();
        RemoteAddressPicker.ItemsSource = addresses;
        RemoteAddressPicker.SelectedItem = addresses.FirstOrDefault(x => Equals(x.Ip, previous)) ?? addresses.FirstOrDefault();
        RemoteAddressPicker.Visibility = addresses.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (addresses.Count == 0) RemoteAddressText.Text = "没有检测到可用的局域网地址";
        RemoteAddressStateText.Text = addresses.Count == 0
            ? "局域网地址：未找到；请连接 Wi-Fi 或网线。"
            : $"局域网地址：{addresses[0].Ip}（可在下方切换网卡）";
    }

    private async void RefreshRemoteStatus_Click(object sender, RoutedEventArgs e) => await RefreshRemoteStatusAsync();

    private async Task RefreshRemoteStatusAsync()
    {
        if (_checkingRemoteStatus) return;
        _checkingRemoteStatus = true;
        RefreshRemoteStatusButton.IsEnabled = false;
        RemoteOverallStatusText.Text = "正在检查这台电脑…";
        try
        {
            var status = await RemoteDesktopTools.CheckAsync();
            _remoteStatus = status;
            _remotePort = status.Port;
            RemoteEditionText.Text = $"Windows 版本：{status.Edition}" + (status.HostSupported == false ? "（不能作为远程桌面被控端）" : "");
            RemoteEnabledText.Text = "远程桌面设置：" + (status.Enabled switch
            {
                true => "已开启",
                false => "未开启",
                null => "无法读取"
            });
            RemoteListenerText.Text = $"本机端口 {status.Port}：" + (status.Listening ? "有程序响应" : "未检测到监听");
            RemoteOverallStatusText.Text = status.HostSupported == false
                ? "这台电脑的 Windows 版本不支持被远程桌面连接；仍可切换到“控制：连接另一台电脑”。"
                : status.Enabled == false
                    ? "远程桌面未开启。点击下方按钮打开 Windows 设置。"
                    : !status.Listening
                        ? "未检测到远程桌面端口监听。请检查 Windows 设置或系统服务。"
                        : RemoteAddressPicker.Items.Count == 0
                            ? "远程桌面端口有响应，但还没有可复制的局域网地址。"
                            : "本机检查通过。请从另一台电脑测试实际连接。";
            RemoteOverallStatusText.Foreground = status.HostSupported == true && status.Enabled == true && status.Listening && RemoteAddressPicker.Items.Count > 0
                ? new SolidColorBrush(Color.FromRgb(21, 128, 61))
                : new SolidColorBrush(Color.FromRgb(180, 83, 9));
            if (RemoteAddressPicker.SelectedItem is LocalAddress address)
                RemoteAddressText.Text = RemoteDesktopTools.BuildRunCommand(address.Ip, _remotePort);
        }
        catch (Exception ex)
        {
            _remoteStatus = null;
            RemoteOverallStatusText.Text = $"检查失败：{ex.Message}";
        }
        finally
        {
            _checkingRemoteStatus = false;
            RefreshRemoteStatusButton.IsEnabled = true;
        }
    }

    private void OpenRemoteSettings_Click(object sender, RoutedEventArgs e)
    {
        try { RemoteDesktopTools.OpenSettings(); }
        catch (Exception ex) { RemoteOverallStatusText.Text = $"无法打开 Windows 设置：{ex.Message}"; }
    }

    private void RemoteTargetInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ConnectRemote_Click(sender, e);
    }

    private void RemoteTargetInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ConnectRemoteButton is null) return;
        ConnectRemoteButton.IsEnabled = !string.IsNullOrWhiteSpace(RemoteTargetInput.Text);
        if (RemoteClientStatusText is not null) RemoteClientStatusText.Text = "";
    }

    private void ConnectRemote_Click(object sender, RoutedEventArgs e)
    {
        var target = RemoteDesktopTools.NormalizeTarget(RemoteTargetInput.Text);
        if (target is null)
        {
            RemoteClientStatusText.Text = "请输入有效的 IPv4 地址或电脑名；需要指定端口时写成 地址:端口。";
            return;
        }
        try
        {
            RemoteDesktopTools.OpenClient(target);
            try
            {
                RemoteDesktopTools.SaveLastTarget(SettingsDirectory, target);
                RemoteClientStatusText.Text = "已打开 Windows 远程桌面连接。Kutu 已记住此地址，下次可直接连接；请按系统提示登录。";
            }
            catch (Exception) { RemoteClientStatusText.Text = "已打开 Windows 远程桌面连接，请按系统提示登录。"; }
        }
        catch (Exception ex) { RemoteClientStatusText.Text = $"无法打开远程桌面连接：{ex.Message}"; }
    }

    private void RefreshAddresses()
    {
        var previous = (AddressPicker.SelectedItem as LocalAddress)?.Ip;
        var addresses = NetworkAddresses.GetCurrent();
        AddressPicker.ItemsSource = addresses;
        AddressPicker.SelectedItem = addresses.FirstOrDefault(x => Equals(x.Ip, previous)) ?? addresses.FirstOrDefault();
        AddressPicker.Visibility = _server is not null && addresses.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (addresses.Count == 0) UrlText.Text = "没有检测到可用的局域网地址";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ChooseButton.IsEnabled = !busy && _server is null;
        StartButton.IsEnabled = !busy && _server is null && _folder is not null;
        StopButton.IsEnabled = !busy && _server is not null;
        CopyButton.IsEnabled = !busy && _server is not null;
        AddressPicker.IsEnabled = !busy && _server is not null;
        AddressPicker.Visibility = _server is not null && AddressPicker.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Version GetCurrentVersion() => typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckForUpdateAsync(silent: false);

    private async Task CheckForUpdateAsync(bool silent)
    {
        if (_checkingUpdate || _installingUpdate) return;
        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        if (!silent) UpdateStatusText.Text = "正在检查…";
        try
        {
            _availableUpdate = await _updater.CheckAsync(GetCurrentVersion());
            InstallUpdateButton.Visibility = _availableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
            UpdateStatusText.Text = _availableUpdate is null
                ? (silent ? "" : "暂无可下载的新版本。新版本发布后可在这里更新。")
                : $"发现新版本 v{_availableUpdate.Version.ToString(3)} · 优先使用 {_availableUpdate.PreferredSource}";
        }
        catch (Exception ex)
        {
            if (!silent) UpdateStatusText.Text = $"检查失败：{ex.Message}";
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_installingUpdate || _availableUpdate is null) return;
        var target = Environment.ProcessPath;
        if (target is null || !Path.GetFileName(target).Equals("Kutu.exe", StringComparison.OrdinalIgnoreCase))
        {
            UpdateStatusText.Text = "请使用发布版 Kutu.exe 更新。";
            return;
        }
        if (MessageBox.Show(this, "将下载新版本并重启 Kutu。正在进行的文件分享会短暂中断，重启后将自动恢复。是否继续？",
                "更新 Kutu", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _installingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        try
        {
            var source = _availableUpdate.PreferredSource;
            var progress = new Progress<int>(value => UpdateStatusText.Text = $"正在从 {source} 下载更新… {value}%");
            var package = await _updater.DownloadBestAsync(_availableUpdate,
                selected => { source = selected; UpdateStatusText.Text = $"正在连接 {selected}…"; }, progress);
            while (!_shareTransition.IsCompleted) await _shareTransition;
            if (_folder is not null) ShareFolderPreference.Save(SettingsDirectory, _folder);
            UpdateStatusText.Text = "正在重启以完成更新…";
            var launch = new ProcessStartInfo(package)
            {
                UseShellExecute = true,
                ArgumentList = { UpdateInstaller.ApplyArgument, target, Environment.ProcessId.ToString() }
            };
            if (_server is not null && _folder is not null) launch.ArgumentList.Add(_folder);
            using var installer = Process.Start(launch) ?? throw new InvalidOperationException("无法启动更新程序。");
            await StopSharingAsync();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"更新失败：{ex.Message}";
            _installingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
        }
    }
}
