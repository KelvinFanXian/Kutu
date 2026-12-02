using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using Kutu.Features.FileShare;
using Kutu.Features.SharedSnippets;

namespace Kutu;

public partial class MainWindow
{
    private SharedSnippetServer? _snippetServer;
    private bool _snippetBusy;
    private static readonly string SnippetDataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutu", "shared-snippets.json");

    private void InitializeSharedSnippets()
    {
        Closed += (_, _) => _snippetServer?.Dispose();
    }

    private void SharedSnippetsNav_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(KutuPage.SharedSnippets);
        RefreshSnippetAddresses();
    }

    private async void StartSnippets_Click(object sender, RoutedEventArgs e)
    {
        if (_snippetBusy || _snippetServer is not null) return;
        SetSnippetBusy(true);
        SharedSnippetServer? server = null;
        try
        {
            server = new SharedSnippetServer(new SharedSnippetStore(SnippetDataPath));
            await server.StartAsync();
            _snippetServer = server;
            SnippetServerStatusText.Text = "正在共享词条。网页可写入、搜索和复制，数据保存在这台电脑上。";
            RefreshSnippetAddresses();
        }
        catch (Exception ex)
        {
            server?.Dispose();
            var socketError = ex.GetBaseException() as SocketException;
            SnippetServerStatusText.Text = socketError?.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => "启动失败：端口 1235 已被其他程序使用。",
                SocketError.AccessDenied => "启动失败：系统阻止了网络监听，请检查网络权限。",
                _ => $"启动失败：{ex.Message}"
            };
        }
        finally { SetSnippetBusy(false); }
    }

    private async void StopSnippets_Click(object sender, RoutedEventArgs e)
    {
        if (_snippetBusy || _snippetServer is null) return;
        SetSnippetBusy(true);
        var server = _snippetServer;
        _snippetServer = null;
        try { await server.StopAsync(); SnippetServerStatusText.Text = "共享已停止，词条仍保存在这台电脑上。"; }
        catch (Exception ex) { SnippetServerStatusText.Text = $"停止时发生错误：{ex.Message}"; }
        finally
        {
            server.Dispose();
            SnippetAddressPicker.ItemsSource = null;
            SnippetUrlText.Text = "开始共享后显示地址";
            SnippetCopyStatusText.Text = "";
            SetSnippetBusy(false);
        }
    }

    private void CopySnippetAddress_Click(object sender, RoutedEventArgs e)
    {
        RefreshSnippetAddresses();
        if (_snippetServer is null || SnippetAddressPicker.SelectedItem is not LocalAddress address)
        {
            SnippetCopyStatusText.Text = "没有可用的局域网 IPv4 地址。请连接 Wi-Fi 或网线后再试。";
            return;
        }
        var url = $"http://{address.Ip}:{_snippetServer.Port}/";
        try
        {
            Clipboard.SetText(url);
            SnippetUrlText.Text = url;
            SnippetCopyStatusText.Text = "已复制。朋友用浏览器打开即可写入和查看词条。";
        }
        catch (Exception ex) { SnippetCopyStatusText.Text = $"剪贴板暂时不可用：{ex.Message}。可手动复制上方地址。"; }
    }

    private void SnippetAddressPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_snippetServer is not null && SnippetAddressPicker.SelectedItem is LocalAddress address)
            SnippetUrlText.Text = $"http://{address.Ip}:{_snippetServer.Port}/";
    }

    private void RefreshSnippetAddresses()
    {
        if (_snippetServer is null) return;
        var previous = (SnippetAddressPicker.SelectedItem as LocalAddress)?.Ip;
        var addresses = NetworkAddresses.GetCurrent();
        SnippetAddressPicker.ItemsSource = addresses;
        SnippetAddressPicker.SelectedItem = addresses.FirstOrDefault(x => Equals(x.Ip, previous)) ?? addresses.FirstOrDefault();
        SnippetAddressPicker.Visibility = addresses.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (addresses.Count == 0) SnippetUrlText.Text = "没有检测到可用的局域网地址";
    }

    private void SetSnippetBusy(bool busy)
    {
        _snippetBusy = busy;
        StartSnippetsButton.IsEnabled = !busy && _snippetServer is null;
        StopSnippetsButton.IsEnabled = !busy && _snippetServer is not null;
        CopySnippetAddressButton.IsEnabled = !busy && _snippetServer is not null;
        SnippetAddressPicker.IsEnabled = !busy && _snippetServer is not null;
        SnippetAddressPicker.Visibility = _snippetServer is not null && SnippetAddressPicker.Items.Count > 1
            ? Visibility.Visible : Visibility.Collapsed;
    }
}
