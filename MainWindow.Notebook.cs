using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Navigation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Kutu.Features.Notebook;

namespace Kutu;

public partial class MainWindow
{
    private static readonly string NotebookDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kutu", "Notebook");
    private static readonly HttpClient NotebookWeatherClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly HttpClient NotebookFontClient = new() { Timeout = TimeSpan.FromSeconds(90) };
    private const string NotebookFontHash = "54B11E8F91184994D44FC8426791ACD10EB0E2E572D1F16631378F9D4B237E3D";
    private static readonly Uri NotebookFontUrl = new("https://www.sentyfont.com/index_htm_files/HanyiSentyFlorCalligraphy.ttf");
    private readonly NotebookStore _notebookStore = new(Path.Combine(NotebookDirectory, "pages.json"));
    private readonly NotebookWeatherService _notebookWeather = new(NotebookWeatherClient);
    private readonly DispatcherTimer _notebookToastTimer = new() { Interval = TimeSpan.FromSeconds(2.2) };
    private readonly DispatcherTimer _notebookWeatherRetryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private bool _renderingNotebook = true;
    private readonly HashSet<Guid> _weatherLoading = [];
    private readonly Dictionary<Guid, DateTimeOffset> _weatherRetryAfter = [];
    private bool _notebookServicesStarted;
    private bool _isNotebookTurning;
    private AxisAngleRotation3D? _notebookTurnRotation;

    private void InitializeNotebook()
    {
        PreviewKeyDown += NotebookWindow_PreviewKeyDown;
        _notebookToastTimer.Tick += (_, _) =>
        {
            _notebookToastTimer.Stop();
            NotebookToast.Visibility = Visibility.Collapsed;
        };
        _notebookWeatherRetryTimer.Tick += (_, _) =>
        {
            if (NotebookPage.Visibility == Visibility.Visible)
                _ = LoadDefaultNotebookWeatherAsync(_notebookStore.CurrentPage.Id);
        };
        _notebookStore.Saved += () => Dispatcher.BeginInvoke(() => ShowNotebookToast("已自动保存到这台电脑。"));
        _notebookStore.SaveFailed += _ => Dispatcher.BeginInvoke(() =>
            ShowNotebookToast("笔记保存失败，请检查磁盘空间或文件夹权限。"));
        NotebookCityInput.Text = _notebookStore.LastCity ?? "成都";
        ApplyNotebookFont();
        RefreshNotebookPage();
        Closing += (_, _) =>
        {
            try { _notebookStore.FlushAsync().GetAwaiter().GetResult(); }
            catch (IOException) { /* The save failure is shown while the window is open. */ }
        };
    }

    private void NotebookNav_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(KutuPage.Notebook);
        RefreshNotebookPage();
        _notebookWeatherRetryTimer.Start();
        _ = LoadDefaultNotebookWeatherAsync(_notebookStore.CurrentPage.Id);
        if (_notebookServicesStarted) return;
        _notebookServicesStarted = true;
        if (_notebookStore.LoadWarning is { } warning) ShowNotebookToast(warning);
        _ = EnsureNotebookFontAsync();
    }

    private void ShowNotebookToast(string message)
    {
        if (NotebookPage.Visibility != Visibility.Visible) return;
        NotebookSaveStatusText.Text = message;
        NotebookToast.Visibility = Visibility.Visible;
        _notebookToastTimer.Stop();
        _notebookToastTimer.Start();
    }

    private void RefreshNotebookPage()
    {
        _renderingNotebook = true;
        try
        {
            var page = _notebookStore.CurrentPage;
            var pages = _notebookStore.Pages;
            NotebookPageJumpToggleButton.Content = $"NO. {(_notebookStore.SelectedIndex + 1):D3}";
            NotebookJumpCountText.Text = $"共 {pages.Count} 页";
            NotebookPreviousButton.IsEnabled = _notebookStore.SelectedIndex > 0;
            NotebookNextButton.IsEnabled = _notebookStore.SelectedIndex < pages.Count - 1;
            NotebookDateText.Text = page.CreatedUtc.ToLocalTime().ToString("yyyy/MM/dd ddd",
                CultureInfo.GetCultureInfo("zh-CN"));
            RefreshNotebookWeatherHeader();
            NotebookBodyInput.Text = page.Body;
            NotebookBodyHint.Visibility = string.IsNullOrEmpty(page.Body) ? Visibility.Visible : Visibility.Collapsed;
            NotebookWeatherStatusText.Text = "";
        }
        finally { _renderingNotebook = false; }
    }

    private void NotebookBody_Changed(object sender, TextChangedEventArgs e)
    {
        if (_renderingNotebook) return;
        _notebookStore.UpdateBody(NotebookBodyInput.Text);
        NotebookBodyHint.Visibility = string.IsNullOrEmpty(NotebookBodyInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NotebookPrevious_Click(object sender, RoutedEventArgs e) => GoToNotebookPage(_notebookStore.SelectedIndex - 1);
    private void NotebookNext_Click(object sender, RoutedEventArgs e) => GoToNotebookPage(_notebookStore.SelectedIndex + 1);

    private void NotebookWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || NotebookPage.Visibility != Visibility.Visible || !IsActive ||
            Keyboard.Modifiers != ModifierKeys.None || NotebookPageJumpPopup.IsOpen ||
            NotebookWeatherPopup.IsOpen ||
            Keyboard.FocusedElement is TextBoxBase or ComboBox or PasswordBox) return;

        if (e.Key == Key.Left) GoToNotebookPage(_notebookStore.SelectedIndex - 1);
        else if (e.Key == Key.Right) GoToNotebookPage(_notebookStore.SelectedIndex + 1);
        else return;
        e.Handled = true;
    }

    private void NotebookPageJumpToggle_Click(object sender, RoutedEventArgs e)
    {
        NotebookPageJumpPopup.IsOpen = !NotebookPageJumpPopup.IsOpen;
        if (!NotebookPageJumpPopup.IsOpen) return;
        NotebookPageJumpInput.Text = (_notebookStore.SelectedIndex + 1).ToString(CultureInfo.InvariantCulture);
        NotebookPageJumpStatusText.Text = "";
        NotebookPageJumpInput.Focus();
        NotebookPageJumpInput.SelectAll();
    }

    private void NotebookPageJumpInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) NotebookPageJump_Click(sender, e);
        else if (e.Key == Key.Escape)
        {
            NotebookPageJumpPopup.IsOpen = false;
            NotebookPageJumpToggleButton.Focus();
        }
        else return;
        e.Handled = true;
    }

    private void NotebookPageJump_Click(object sender, RoutedEventArgs e)
    {
        if (_isNotebookTurning) return;
        if (!int.TryParse(NotebookPageJumpInput.Text.Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var pageNumber) ||
            pageNumber < 1 || pageNumber > _notebookStore.Pages.Count)
        {
            NotebookPageJumpStatusText.Text = $"请输入 1–{_notebookStore.Pages.Count} 的页码。";
            NotebookPageJumpInput.Focus();
            NotebookPageJumpInput.SelectAll();
            return;
        }
        GoToNotebookPage(pageNumber - 1);
        NotebookPageJumpPopup.IsOpen = false;
        NotebookPageJumpToggleButton.Focus();
    }

    private void GoToNotebookPage(int index)
    {
        if (_isNotebookTurning || index < 0 || index >= _notebookStore.Pages.Count ||
            index == _notebookStore.SelectedIndex) return;
        var oldPage = CaptureNotebookPaper();
        var backward = index < _notebookStore.SelectedIndex;
        if (!_notebookStore.SelectPage(index)) return;
        RefreshNotebookPage();
        BeginNotebookPageTurn(oldPage, backward);
        _ = LoadDefaultNotebookWeatherAsync(_notebookStore.CurrentPage.Id);
    }

    private RenderTargetBitmap? CaptureNotebookPaper()
    {
        NotebookPaper.UpdateLayout();
        var width = NotebookPaper.ActualWidth;
        var height = NotebookPaper.ActualHeight;
        if (width < 1 || height < 1 || NotebookPage.Visibility != Visibility.Visible) return null;
        var dpi = VisualTreeHelper.GetDpi(NotebookPaper);
        const double renderScale = 0.75;
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(width * dpi.DpiScaleX * renderScale)),
            Math.Max(1, (int)Math.Ceiling(height * dpi.DpiScaleY * renderScale)),
            96 * dpi.DpiScaleX * renderScale, 96 * dpi.DpiScaleY * renderScale, PixelFormats.Pbgra32);
        bitmap.Render(NotebookPaper);
        bitmap.Freeze();
        return bitmap;
    }

    private void BeginNotebookPageTurn(RenderTargetBitmap? oldPage, bool backward)
    {
        if (oldPage is null) return;
        var width = NotebookPaper.ActualWidth;
        var height = NotebookPaper.ActualHeight;
        if (width < 1 || height < 1) return;
        var movingPage = backward ? CaptureNotebookPaper() : oldPage;
        if (movingPage is null) return;
        const double spine = 38;
        var cropX = (int)Math.Round(spine * movingPage.DpiX / 96);
        if (cropX >= movingPage.PixelWidth) return;
        var face = new CroppedBitmap(movingPage,
            new Int32Rect(cropX, 0, movingPage.PixelWidth - cropX, movingPage.PixelHeight));
        face.Freeze();

        NotebookTurnBackdrop.Source = backward ? oldPage : null;
        NotebookTurnBackdrop.Visibility = backward ? Visibility.Visible : Visibility.Collapsed;
        // A lifted sheet projects slightly beyond the right edge before it folds inward.
        const double turnBleed = 64;
        var viewportWidth = width + turnBleed;
        var cameraDistance = width * 3;
        NotebookTurnViewport.Camera = new PerspectiveCamera(
            new Point3D(viewportWidth / 2, height / 2, cameraDistance), new Vector3D(0, 0, -1),
            new Vector3D(0, 1, 0),
            2 * Math.Atan(viewportWidth / (2 * cameraDistance)) * 180 / Math.PI);
        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection
            {
                new(spine, height, 0), new(width, height, 0),
                new(spine, 0, 0), new(width, 0, 0)
            },
            TextureCoordinates = new PointCollection
            {
                new(0, 0), new(1, 0), new(0, 1), new(1, 1)
            },
            TriangleIndices = new Int32Collection { 0, 2, 1, 1, 2, 3 }
        };
        _notebookTurnRotation = new AxisAngleRotation3D(new Vector3D(0, 1, 0), backward ? -89 : 0);
        var sheet = new GeometryModel3D(mesh,
            new DiffuseMaterial(new ImageBrush(face) { Stretch = Stretch.Fill }))
        {
            Transform = new RotateTransform3D(_notebookTurnRotation, spine, height / 2, 0)
        };
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.White));
        scene.Children.Add(sheet);
        NotebookTurnViewport.Children.Clear();
        NotebookTurnViewport.Children.Add(new ModelVisual3D { Content = scene });
        NotebookPageTurnLayer.Visibility = Visibility.Visible;
        _isNotebookTurning = true;

        var animation = new DoubleAnimation(backward ? -89 : 0, backward ? 0 : -89,
            TimeSpan.FromMilliseconds(620))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        var shade = new DoubleAnimationUsingKeyFrames();
        shade.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromPercent(0)));
        shade.KeyFrames.Add(new LinearDoubleKeyFrame(0.35, KeyTime.FromPercent(0.55)));
        shade.KeyFrames.Add(new LinearDoubleKeyFrame(0.06, KeyTime.FromPercent(1)));
        shade.Duration = animation.Duration;
        animation.Completed += (_, _) => EndNotebookPageTurn();
        NotebookSpineShade.BeginAnimation(OpacityProperty, shade);
        _notebookTurnRotation.BeginAnimation(AxisAngleRotation3D.AngleProperty, animation);
    }

    private void EndNotebookPageTurn()
    {
        NotebookPageTurnLayer.Visibility = Visibility.Collapsed;
        _notebookTurnRotation?.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
        NotebookSpineShade.BeginAnimation(OpacityProperty, null);
        NotebookTurnViewport.Children.Clear();
        NotebookTurnBackdrop.Source = null;
        _notebookTurnRotation = null;
        _isNotebookTurning = false;
    }

    private void NotebookWeatherToggle_Click(object sender, RoutedEventArgs e) =>
        NotebookWeatherPopup.IsOpen = !NotebookWeatherPopup.IsOpen;

    private void NotebookAdd_Click(object sender, RoutedEventArgs e)
    {
        if (_isNotebookTurning) return;
        var oldPage = CaptureNotebookPaper();
        _notebookStore.AddPage();
        RefreshNotebookPage();
        BeginNotebookPageTurn(oldPage, backward: false);
        NotebookBodyInput.Focus();
        ShowNotebookToast("新的一页已建立。");
        _ = LoadDefaultNotebookWeatherAsync(_notebookStore.CurrentPage.Id);
    }

    private void NotebookDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_isNotebookTurning) return;
        var page = _notebookStore.CurrentPage;
        if (!string.IsNullOrWhiteSpace(page.Body))
        {
            var answer = MessageBox.Show(this, "确定删除这一页吗？删除后无法恢复。", "删除笔记页",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;
        }
        _notebookStore.DeleteCurrentPage();
        RefreshNotebookPage();
        ShowNotebookToast("这一页已删除。");
        _ = LoadDefaultNotebookWeatherAsync(_notebookStore.CurrentPage.Id);
    }

    private void NotebookOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(NotebookDirectory);
            Process.Start(new ProcessStartInfo(NotebookDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowNotebookToast("无法打开笔记文件夹，请检查文件夹权限。");
        }
    }

    private void ApplyNotebookFont()
    {
        var localFont = Path.Combine(NotebookDirectory, "KoteFont.ttf");
        if (!File.Exists(localFont)) return;
        try
        {
            var family = Fonts.GetFontFamilies(NotebookDirectory).FirstOrDefault();
            if (family is not null)
            {
                NotebookBodyInput.FontFamily = family;
                NotebookBodyHint.FontFamily = family;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The built-in Windows calligraphy font remains available if the local font is unreadable.
        }
    }

    private async Task EnsureNotebookFontAsync()
    {
        var destination = Path.Combine(NotebookDirectory, "KoteFont.ttf");
        if (File.Exists(destination)) return;
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(NotebookDirectory);
            using var response = await NotebookFontClient.GetAsync(NotebookFontUrl,
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            const long limit = 20L * 1024 * 1024;
            if (response.Content.Headers.ContentLength is > limit) throw new InvalidDataException("字体文件过大。");
            await using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 64 * 1024, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                long total = 0;
                int count;
                while ((count = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    total += count;
                    if (total > limit) throw new InvalidDataException("字体文件过大。");
                    await output.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                }
            }
            await using (var file = File.OpenRead(temporary))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(file).ConfigureAwait(false));
                if (!hash.Equals(NotebookFontHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("字体校验失败。");
            }
            File.Move(temporary, destination, overwrite: false);
            if (!Dispatcher.HasShutdownStarted) _ = Dispatcher.BeginInvoke(() =>
            {
                ApplyNotebookFont();
                ShowNotebookToast("簪花小楷已就绪。");
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or
                                   UnauthorizedAccessException or InvalidDataException)
        {
            if (!Dispatcher.HasShutdownStarted) _ = Dispatcher.BeginInvoke(() =>
            {
                if (File.Exists(destination)) ApplyNotebookFont();
                else ShowNotebookToast("簪花小楷暂时无法下载，当前使用系统楷体。");
            });
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
        }
    }

    private async Task LoadDefaultNotebookWeatherAsync(Guid pageId)
    {
        if (!_notebookStore.Pages.Any(page => page.Id == pageId && NeedsNotebookWeather(page.Weather)) ||
            _weatherLoading.Contains(pageId) ||
            (_weatherRetryAfter.TryGetValue(pageId, out var retryAfter) && retryAfter > DateTimeOffset.UtcNow)) return;

        _weatherLoading.Add(pageId);
        if (_notebookStore.CurrentPage.Id == pageId) RefreshNotebookWeatherHeader();
        try
        {
            var result = await _notebookWeather.FetchBestAsync("成都");
            if (result.Weather is { } weather)
            {
                _weatherRetryAfter.Remove(pageId);
                if (_notebookStore.Pages.Any(page => page.Id == pageId && NeedsNotebookWeather(page.Weather)))
                    RecordNotebookWeather(pageId, weather);
            }
            else if (_notebookStore.Pages.Any(page => page.Id == pageId && NeedsNotebookWeather(page.Weather)))
                MarkDefaultNotebookWeatherUnavailable(pageId);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            if (_notebookStore.Pages.Any(page => page.Id == pageId && NeedsNotebookWeather(page.Weather)))
                MarkDefaultNotebookWeatherUnavailable(pageId);
        }
        finally
        {
            _weatherLoading.Remove(pageId);
            if (_notebookStore.CurrentPage.Id == pageId) RefreshNotebookWeatherHeader();
        }
    }

    private static bool NeedsNotebookWeather(NotebookWeather? weather) =>
        weather is null || weather.Condition == "天气未知";

    private void MarkDefaultNotebookWeatherUnavailable(Guid pageId)
    {
        var firstFailure = !_weatherRetryAfter.ContainsKey(pageId);
        _weatherRetryAfter[pageId] = DateTimeOffset.UtcNow.AddMinutes(1);
        if (firstFailure && _notebookStore.CurrentPage.Id == pageId)
            ShowNotebookToast("成都天气暂时无法获取，稍后会自动重试。");
    }

    private void RefreshNotebookWeatherHeader()
    {
        var page = _notebookStore.CurrentPage;
        if (page.Weather is { } weather && !NeedsNotebookWeather(weather))
        {
            NotebookWeatherText.Text = $"{weather.Condition} {weather.LowCelsius}–{weather.HighCelsius}°C";
            NotebookWeatherText.ToolTip = $"{weather.City} · 记录于 {weather.ObservedUtc.ToLocalTime():yyyy/MM/dd HH:mm} · 来源 {weather.Source}";
        }
        else
        {
            NotebookWeatherText.Text = _weatherLoading.Contains(page.Id) ? "查询天气中…" :
                _weatherRetryAfter.ContainsKey(page.Id) ? "天气暂不可用" : "天气待获取";
            NotebookWeatherText.ToolTip = "默认查询成都天气；失败后自动重试，也可点右侧天气图标手动查询。";
        }
    }

    private async void NotebookWeather_Click(object sender, RoutedEventArgs e)
    {
        var city = NotebookCityInput.Text.Trim();
        var pageId = _notebookStore.CurrentPage.Id;
        NotebookCityWeatherButton.IsEnabled = false;
        NotebookLocationWeatherButton.IsEnabled = false;
        NotebookWeatherStatusText.Text = "正在查询天气…";
        try
        {
            var result = await _notebookWeather.FetchBestAsync(city);
            if (result.Weather is null)
            {
                NotebookWeatherStatusText.Text = result.Error ?? "未找到天气。";
                return;
            }
            RecordNotebookWeather(pageId, result.Weather);
            _notebookStore.RememberCity(city);
            NotebookWeatherStatusText.Text = $"已记录 {result.Weather.City} 的天气。";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            NotebookWeatherStatusText.Text = "天气暂时无法获取，请稍后再试；笔记可以照常编辑。";
        }
        finally
        {
            NotebookCityWeatherButton.IsEnabled = true;
            NotebookLocationWeatherButton.IsEnabled = true;
        }
    }

    private async void NotebookLocationWeather_Click(object sender, RoutedEventArgs e)
    {
        var pageId = _notebookStore.CurrentPage.Id;
        NotebookCityWeatherButton.IsEnabled = false;
        NotebookLocationWeatherButton.IsEnabled = false;
        NotebookWeatherStatusText.Text = "正在通过 Windows 获取当前位置…";
        try
        {
            var location = await NotebookLocationService.GetCurrentAsync();
            if (!location.HasCoordinates)
            {
                NotebookWeatherStatusText.Text = location.Error;
                return;
            }
            NotebookWeatherStatusText.Text = "已取得大致位置，正在查询天气…";
            var result = await _notebookWeather.FetchBestCoordinatesAsync(location.Latitude!.Value,
                location.Longitude!.Value);
            if (result.Weather is null)
            {
                NotebookWeatherStatusText.Text = result.Error;
                return;
            }
            RecordNotebookWeather(pageId, result.Weather);
            NotebookWeatherStatusText.Text = "已记录当前位置的天气。";
        }
        catch (Exception)
        {
            NotebookWeatherStatusText.Text = "定位或天气查询暂时不可用，可输入城市查询；笔记可以照常编辑。";
        }
        finally
        {
            NotebookCityWeatherButton.IsEnabled = true;
            NotebookLocationWeatherButton.IsEnabled = true;
        }
    }

    private void RecordNotebookWeather(Guid pageId, NotebookWeather weather)
    {
        _notebookStore.UpdateWeather(pageId, weather);
        if (_notebookStore.CurrentPage.Id == pageId) RefreshNotebookWeatherHeader();
    }

    private void NotebookLocationSettings_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            NotebookWeatherStatusText.Text = "无法打开系统设置，请在 Windows 设置中搜索“定位”。";
        }
    }

    private void NotebookWeatherSource_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            NotebookWeatherStatusText.Text = "无法打开来源页面，请检查默认浏览器。";
        }
        e.Handled = true;
    }
}
