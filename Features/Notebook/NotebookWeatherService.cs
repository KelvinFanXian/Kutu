using System.Net.Http;
using System.Text.Json;

namespace Kutu.Features.Notebook;

internal sealed record NotebookWeatherResult(NotebookWeather? Weather, string? Error);

internal sealed class NotebookWeatherService(HttpClient client)
{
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
        return new NotebookWeather(city, DescribeCode(code), (int)Math.Round(low), (int)Math.Round(high),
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
