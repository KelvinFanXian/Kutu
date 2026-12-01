using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Kutu.Features.FileShare;
using Kutu.Features.Updates;
using System.Diagnostics;

namespace Kutu;

public partial class MainWindow : Window
{
    private ShareServer? _server;
    private string? _folder;
    private bool _busy;
    private static readonly HttpClient UpdateClient = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly ReleaseUpdater _updater = new(UpdateClient);
    private UpdateChoice? _availableUpdate;
    private bool _checkingUpdate;
    private bool _installingUpdate;

    public MainWindow()
    {
        InitializeComponent();
        ShowPage(remoteDesktop: false);
        Closed += (_, _) => _server?.Dispose();
        VersionText.Text = $"v{GetCurrentVersion().ToString(3)}";
        Loaded += async (_, _) =>
        {
            RefreshRemoteAddresses();
            await CheckForUpdateAsync(silent: true);
        };
    }

    private void FileShareNav_Click(object sender, RoutedEventArgs e) => ShowPage(remoteDesktop: false);

    private void RemoteDesktopNav_Click(object sender, RoutedEventArgs e) => ShowPage(remoteDesktop: true);

    private void ShowPage(bool remoteDesktop)
    {
        FileSharePage.Visibility = remoteDesktop ? Visibility.Collapsed : Visibility.Visible;
        RemoteDesktopPage.Visibility = remoteDesktop ? Visibility.Visible : Visibility.Collapsed;
        FileShareNavButton.Background = remoteDesktop ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(232, 238, 250));
        RemoteDesktopNavButton.Background = remoteDesktop ? new SolidColorBrush(Color.FromRgb(232, 238, 250)) : Brushes.Transparent;
        FileShareNavButton.Foreground = remoteDesktop ? new SolidColorBrush(Color.FromRgb(71, 85, 105)) : new SolidColorBrush(Color.FromRgb(35, 66, 117));
        RemoteDesktopNavButton.Foreground = remoteDesktop ? new SolidColorBrush(Color.FromRgb(35, 66, 117)) : new SolidColorBrush(Color.FromRgb(71, 85, 105));
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择要分享的文件夹", Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        _folder = dialog.FolderName;
        FolderText.Text = _folder;
        StatusText.Text = "文件夹已选择。点击“开始分享”。";
        StartButton.IsEnabled = _server is null && !_busy;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_folder is null || !Directory.Exists(_folder))
        {
            StatusText.Text = "文件夹不存在，请重新选择。";
            return;
        }

        SetBusy(true);
        var server = new ShareServer(_folder);
        try
        {
            await server.StartAsync();
            _server = server;
            StatusText.Text = $"正在分享：{_folder}";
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

    private async void Stop_Click(object sender, RoutedEventArgs e)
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
        var url = $"http://{address.Ip}:{_server.Port}/";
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
            UrlText.Text = $"http://{address.Ip}:{_server.Port}/";
    }

    private void CopyRemoteAddress_Click(object sender, RoutedEventArgs e)
    {
        RefreshRemoteAddresses();
        if (RemoteAddressPicker.SelectedItem is not LocalAddress address)
        {
            RemoteGuide.Visibility = Visibility.Collapsed;
            RemoteCopyStatusText.Text = "未找到可用的局域网 IPv4 地址。请连接 Wi-Fi 或网线后再试。";
            return;
        }

        var remoteAddress = address.Ip.ToString();
        try
        {
            Clipboard.SetText(remoteAddress);
            RemoteAddressText.Text = remoteAddress;
            RemoteCopyStatusText.Text = "已复制。接下来在另一台电脑按下方步骤连接。";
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
            RemoteAddressText.Text = address.Ip.ToString();
    }

    private void RefreshRemoteAddresses()
    {
        var previous = (RemoteAddressPicker.SelectedItem as LocalAddress)?.Ip;
        var addresses = NetworkAddresses.GetCurrent();
        RemoteAddressPicker.ItemsSource = addresses;
        RemoteAddressPicker.SelectedItem = addresses.FirstOrDefault(x => Equals(x.Ip, previous)) ?? addresses.FirstOrDefault();
        if (addresses.Count == 0) RemoteAddressText.Text = "没有检测到可用的局域网地址";
    }

    private void RefreshAddresses()
    {
        var previous = (AddressPicker.SelectedItem as LocalAddress)?.Ip;
        var addresses = NetworkAddresses.GetCurrent();
        AddressPicker.ItemsSource = addresses;
        AddressPicker.SelectedItem = addresses.FirstOrDefault(x => Equals(x.Ip, previous)) ?? addresses.FirstOrDefault();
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
                ? (silent ? "" : "当前已是最新版本，或尚未发布新版本。")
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
        if (MessageBox.Show(this, "将下载新版本并重启 Kutu。重启时当前文件分享会停止，是否继续？",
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
            UpdateStatusText.Text = "正在重启以完成更新…";
            Process.Start(new ProcessStartInfo(package)
            {
                UseShellExecute = true,
                ArgumentList = { "--kutu-apply-update", target, Environment.ProcessId.ToString() }
            });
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
