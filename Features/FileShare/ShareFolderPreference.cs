using System.IO;

namespace Kutu.Features.FileShare;

internal static class ShareFolderPreference
{
    private const string FileName = "share-folder.txt";

    internal static string? Load(string settingsDirectory)
    {
        try
        {
            var folder = File.ReadAllText(Path.Combine(settingsDirectory, FileName));
            return Path.IsPathFullyQualified(folder) ? folder : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static void Save(string settingsDirectory, string folder)
    {
        Directory.CreateDirectory(settingsDirectory);
        var path = Path.Combine(settingsDirectory, FileName);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, folder);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
