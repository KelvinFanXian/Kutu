using Windows.Devices.Geolocation;

namespace Kutu.Features.Notebook;

internal sealed record NotebookLocationResult(double? Latitude, double? Longitude, string? Error)
{
    internal bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;
}

internal static class NotebookLocationService
{
    // RequestAccessAsync must be called from the foreground UI thread.
    internal static async Task<NotebookLocationResult> GetCurrentAsync()
    {
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
                return new(null, null, "Windows 未允许定位。可打开定位设置，或输入城市查询。");

            var locator = new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
            var position = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(12));
            var coordinates = position.Coordinate.Point.Position;
            return new(coordinates.Latitude, coordinates.Longitude, null);
        }
        catch (Exception)
        {
            return new(null, null, "Windows 暂时无法获取当前位置。请检查系统定位开关，或输入城市查询。");
        }
    }
}
