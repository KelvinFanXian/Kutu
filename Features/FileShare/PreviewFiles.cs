using System.IO;

namespace Kutu.Features.FileShare;

internal static class PreviewFiles
{
    public const long MaxImageBytes = 50L * 1024 * 1024;
    public const long MaxPdfBytes = 100L * 1024 * 1024;
    public const long MaxTextBytes = 2L * 1024 * 1024;
    public const long MaxOfficeBytes = 20L * 1024 * 1024;

    public static string Kind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" => "image",
        ".pdf" => "pdf",
        ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".log" or ".ini" or
        ".yaml" or ".yml" or ".css" or ".js" or ".ts" or ".cs" or ".py" or
        ".html" or ".htm" or ".sql" or ".ps1" or ".sh" => "text",
        ".mp3" or ".wav" or ".ogg" or ".m4a" or ".aac" or ".flac" => "audio",
        ".mp4" or ".webm" or ".mov" or ".m4v" or ".ogv" => "video",
        ".docx" or ".xlsx" or ".pptx" => "office",
        _ => "none"
    };

    public static bool CanPreview(string path, long size) => Kind(path) switch
    {
        "image" => size <= MaxImageBytes,
        "pdf" => size <= MaxPdfBytes,
        "text" => size <= MaxTextBytes,
        "office" => size <= MaxOfficeBytes,
        "audio" or "video" => true,
        _ => false
    };

    public static string? ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".pdf" => "application/pdf",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        ".m4a" => "audio/mp4",
        ".aac" => "audio/aac",
        ".flac" => "audio/flac",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".ogv" => "video/ogg",
        _ when Kind(path) == "text" => "text/plain; charset=utf-8",
        _ => null
    };
}
