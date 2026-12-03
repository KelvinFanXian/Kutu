using System.Net.Http;
using System.Globalization;
using System.Text.Json;

namespace Kutu.Features.Notebook;

internal sealed record NotebookWeatherResult(NotebookWeather? Weather, string? Error);

internal sealed class NotebookWeatherService(HttpClient client)
{
    internal Task<NotebookWeatherResult> FetchBestAsync(string city, CancellationToken cancellationToken = default)
    {
        city = city.Trim();
        if (city.Length < 2 || city.Length > 80)
            return Task.FromResult(new NotebookWeatherResult(null, "请输入至少 2 个字的城市名。"));
        return FirstAvailableAsync(token => FetchAsync(city, token),
            token => FetchWttrAsync(Uri.EscapeDataString(city), city, token), cancellationToken);
    }

    internal Task<NotebookWeatherResult> FetchBestCoordinatesAsync(double latitude, double longitude,
        string label = "当前位置", CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180)
            return Task.FromResult(new NotebookWeatherResult(null, "当前位置数据无效，可改用城市查询。"));
        var location = latitude.ToString(CultureInfo.InvariantCulture) + "," +
            longitude.ToString(CultureInfo.InvariantCulture);
        return FirstAvailableAsync(token => FetchCoordinatesAsync(latitude, longitude, label, token),
            token => FetchWttrAsync(location, label, token), cancellationToken);
    }

    private static async Task<NotebookWeatherResult> FirstAvailableAsync(
        Func<CancellationToken, Task<NotebookWeatherResult>> openMeteo,
        Func<CancellationToken, Task<NotebookWeatherResult>> wttr, CancellationToken cancellationToken)
    {
        using var requests = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var firstTask = openMeteo(requests.Token);
        var secondTask = wttr(requests.Token);
        var completed = await Task.WhenAny(firstTask, secondTask);
        var first = await completed;
        if (first.Weather is not null)
        {
            await requests.CancelAsync();
            return first;
        }
        var other = await (completed == firstTask ? secondTask : firstTask);
        return other.Weather is not null ? other : new(null,
            "两个天气来源暂时都无法获取结果，稍后会自动重试；笔记可以照常编辑。");
    }

    private async Task<NotebookWeatherResult> FetchWttrAsync(string location, string label,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync($"https://wttr.in/{location}?format=j1", cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var data = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return new(ParseWttr(data.RootElement, label), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
                   KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return new(null, "wttr.in 暂时无法获取天气。");
        }
    }

    internal static NotebookWeather ParseWttr(JsonElement json, string label)
    {
        if (json.TryGetProperty("data", out var nested)) json = nested;
        var current = json.GetProperty("current_condition")[0];
        var daily = json.GetProperty("weather")[0];
        var code = int.Parse(current.GetProperty("weatherCode").GetString()!, CultureInfo.InvariantCulture);
        var low = int.Parse(daily.GetProperty("mintempC").GetString()!, CultureInfo.InvariantCulture);
        var high = int.Parse(daily.GetProperty("maxtempC").GetString()!, CultureInfo.InvariantCulture);
        if (low is < -100 or > 70 || high is < -100 or > 70 || low > high)
            throw new JsonException("天气温度无效。");
        var condition = DescribeWttrCode(code);
        if (condition == "天气未知") throw new JsonException("无法识别天气代码。");
        return new NotebookWeather(label, condition, low, high, DateTimeOffset.UtcNow, "wttr.in");
    }

    private static string DescribeWttrCode(int code) => code switch
    {
        113 => "晴",
        116 => "多云",
        119 or 122 => "阴",
        143 or 248 or 260 => "雾",
        149 => "霾",
        176 or 263 or 266 or 281 or 284 or 293 or 296 or 299 or 302 or 305 or 308 or 311 or 314 or 317 or 320 or 353 or 356 or 359 => "雨",
        179 or 182 or 185 or 227 or 230 or 323 or 326 or 329 or 332 or 335 or 338 or 350 or 362 or 365 or 368 or 371 or 374 or 377 or 392 or 395 => "雪",
        200 or 386 or 389 => "雷雨",
        _ => "天气未知"
    };

    internal async Task<NotebookWeatherResult> FetchAsync(string city, CancellationToken cancellationToken = default)
    {
        city = city.Trim();
        if (city.Length < 2 || city.Length > 80)
            return new(null, "请输入至少 2 个字的城市名。");

        try
        {
            var searchUrl = "https://geocoding-api.open-meteo.com/v1/search?name=" +
                Uri.EscapeDataString(city) + "&count=1&language=zh&format=json";
            using var searchResponse = await client.GetAsync(searchUrl, cancellationToken);
            searchResponse.EnsureSuccessStatusCode();
            await using var searchStream = await searchResponse.Content.ReadAsStreamAsync(cancellationToken);
            using var locations = await JsonDocument.ParseAsync(searchStream, cancellationToken: cancellationToken);
            if (!locations.RootElement.TryGetProperty("results", out var results) ||
                results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
                return new(null, "未找到这个城市，请试试“城市, 省份”。");

            var location = results[0];
            var latitude = location.GetProperty("latitude").GetDouble();
            var longitude = location.GetProperty("longitude").GetDouble();
            var name = location.GetProperty("name").GetString() ?? city;
            var area = location.TryGetProperty("admin1", out var admin1) ? admin1.GetString() : null;
            var cityLabel = string.IsNullOrWhiteSpace(area) || area == name ? name : $"{name} · {area}";
            return await FetchCoordinatesAsync(latitude, longitude, cityLabel, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
                   KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(null, "天气暂时无法获取，请检查网络或稍后再试；笔记可以照常编辑。");
        }
    }

    internal async Task<NotebookWeatherResult> FetchCoordinatesAsync(double latitude, double longitude,
        string label = "当前位置", CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180)
            return new(null, "当前位置数据无效，可改用城市查询。");
        try
        {
            var forecastUrl = $"https://api.open-meteo.com/v1/forecast?latitude={latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
                $"&longitude={longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
                "&current=weather_code&daily=temperature_2m_min,temperature_2m_max&timezone=auto&forecast_days=1";
            using var forecastResponse = await client.GetAsync(forecastUrl, cancellationToken);
            forecastResponse.EnsureSuccessStatusCode();
            await using var forecastStream = await forecastResponse.Content.ReadAsStreamAsync(cancellationToken);
            using var forecast = await JsonDocument.ParseAsync(forecastStream, cancellationToken: cancellationToken);
            return new(ParseForecast(forecast.RootElement, label), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or
                   KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(null, "天气暂时无法获取，请检查网络或稍后再试；笔记可以照常编辑。");
        }
    }

    internal static NotebookWeather ParseForecast(JsonElement forecast, string city)
    {
        var code = forecast.GetProperty("current").GetProperty("weather_code").GetInt32();
        var daily = forecast.GetProperty("daily");
        var low = daily.GetProperty("temperature_2m_min")[0].GetDouble();
        var high = daily.GetProperty("temperature_2m_max")[0].GetDouble();
        if (!double.IsFinite(low) || !double.IsFinite(high) || low > high)
            throw new JsonException("天气温度无效。");
        var condition = DescribeCode(code);
        if (condition == "天气未知") throw new JsonException("无法识别天气代码。");
        return new NotebookWeather(city, condition, (int)Math.Round(low), (int)Math.Round(high),
            DateTimeOffset.UtcNow);
    }

    internal static string DescribeCode(int code) => code switch
    {
        0 or 1 => "晴",
        2 => "多云",
        3 => "阴",
        45 or 48 => "雾",
        51 or 53 or 55 => "细雨",
        56 or 57 or 66 or 67 => "冻雨",
        61 => "小雨",
        63 => "中雨",
        65 => "大雨",
        71 or 73 or 75 or 77 => "雪",
        80 or 81 or 82 => "阵雨",
        85 or 86 => "阵雪",
        95 or 97 => "雷雨",
        96 or 99 => "雷雹",
        _ => "天气未知"
    };
}
