using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Kutu.Features.FileShare;

internal static class OfficePreview
{
    private const int MaxCharacters = 100_000;
    private const long MaxXmlBytes = 8L * 1024 * 1024;
    private const long MaxTotalXmlBytes = 16L * 1024 * 1024;

    public static string ReadText(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var result = new StringBuilder();
        long totalXmlBytes = 0;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".docx")
        {
            var document = ReadXml(archive.GetEntry("word/document.xml"), ref totalXmlBytes);
            if (document is not null) AppendParagraphs(result, document);
        }
        else if (extension == ".pptx")
        {
            foreach (var entry in archive.Entries.Where(entry =>
                         entry.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal) &&
                         entry.FullName.EndsWith(".xml", StringComparison.Ordinal) &&
                         entry.FullName.IndexOf('/', "ppt/slides/".Length) < 0).OrderBy(entry => SlideNumber(entry.FullName)))
            {
                var slide = ReadXml(entry, ref totalXmlBytes);
                if (slide is null) continue;
                Append(result, $"第 {SlideNumber(entry.FullName)} 页\n");
                AppendParagraphs(result, slide);
                if (result.Length >= MaxCharacters) break;
            }
        }
        else if (extension == ".xlsx")
        {
            var shared = ReadXml(archive.GetEntry("xl/sharedStrings.xml"), ref totalXmlBytes)?
                .Descendants().Where(element => element.Name.LocalName == "si")
                .Select(element => string.Concat(element.Descendants().Where(child => child.Name.LocalName == "t")
                    .Select(child => child.Value))).ToArray() ?? [];
            foreach (var entry in archive.Entries.Where(entry =>
                         entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) &&
                         entry.FullName.EndsWith(".xml", StringComparison.Ordinal) &&
                         entry.FullName.IndexOf('/', "xl/worksheets/".Length) < 0).OrderBy(entry => SlideNumber(entry.FullName)))
            {
                var sheet = ReadXml(entry, ref totalXmlBytes);
                if (sheet is null) continue;
                Append(result, $"工作表 {SlideNumber(entry.FullName)}\n");
                foreach (var row in sheet.Descendants().Where(element => element.Name.LocalName == "row"))
                {
                    var cells = row.Elements().Where(element => element.Name.LocalName == "c")
                        .Select(cell => CellText(cell, shared)).ToArray();
                    Append(result, string.Join("\t", cells) + "\n");
                    if (result.Length >= MaxCharacters) break;
                }
                if (result.Length >= MaxCharacters) break;
            }
        }
        return result.Length == 0 ? "此文件没有可提取的文字内容。" : result.ToString().TrimEnd();
    }

    private static XDocument? ReadXml(ZipArchiveEntry? entry, ref long totalBytes)
    {
        if (entry is null) return null;
        totalBytes += entry.Length;
        if (entry.Length > MaxXmlBytes || totalBytes > MaxTotalXmlBytes)
            throw new InvalidDataException("Office 文件内容过大，无法预览。");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxXmlBytes
        });
        return XDocument.Load(reader);
    }

    private static void AppendParagraphs(StringBuilder result, XDocument document)
    {
        foreach (var paragraph in document.Descendants().Where(element => element.Name.LocalName == "p"))
        {
            var text = string.Concat(paragraph.Descendants().Where(element => element.Name.LocalName == "t")
                .Select(element => element.Value));
            Append(result, text + "\n");
            if (result.Length >= MaxCharacters) break;
        }
    }

    private static string CellText(XElement cell, string[] shared)
    {
        var value = cell.Elements().FirstOrDefault(element => element.Name.LocalName == "v")?.Value;
        var type = cell.Attribute("t")?.Value;
        if (type == "s" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            return index >= 0 && index < shared.Length ? shared[index] : "";
        if (type == "inlineStr")
            return string.Concat(cell.Descendants().Where(element => element.Name.LocalName == "t")
                .Select(element => element.Value));
        return value ?? "";
    }

    private static int SlideNumber(string name)
    {
        var digits = new string(Path.GetFileNameWithoutExtension(name).Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number : 0;
    }

    private static void Append(StringBuilder result, string text)
    {
        var available = MaxCharacters - result.Length;
        if (available <= 0) return;
        result.Append(text.AsSpan(0, Math.Min(text.Length, available)));
        if (text.Length > available) result.Append("\n…预览到此为止，请下载原文件查看其余内容。");
    }
}
