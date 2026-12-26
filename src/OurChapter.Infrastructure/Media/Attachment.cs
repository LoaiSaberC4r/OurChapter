using System.IO.Compression;
using System.Text;
using System.Xml;
namespace OurChapter.Infrastructure.Media;

internal static class Attachment
{
    public static void Check(Stream stream, string mime)
    {
        if (mime == "text/plain")
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 4096, true);
            var chars = new char[4096];
            int count;
            while ((count = reader.Read(chars)) > 0)
                for (var i = 0; i < count; i++)
                    Require(!char.IsControl(chars[i]) || chars[i] is '\n' or '\r' or '\t', "media.signature");
            return;
        }
        if (mime == "application/pdf")
        {
            var tail = new byte[Math.Min(stream.Length, 2048)];
            stream.Seek(-tail.Length, SeekOrigin.End);
            stream.ReadExactly(tail);
            Require(tail.AsSpan().IndexOf("%%EOF"u8) >= 0 && tail.AsSpan().IndexOf("startxref"u8) >= 0, "media.signature");
            return;
        }
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        Require(zip.Entries.Count is > 0 and <= 4096, "media.signature");
        long expanded = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var path = entry.FullName;
            Require(path.Length is > 0 and <= 260 && !path.Any(c => char.IsControl(c) || c is ':' or '\\') &&
                path.Split('/').All(p => p is not ("" or "." or "..")) && !entry.IsEncrypted &&
                !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase) &&
                seen.Add(path), "media.signature");
            Require(entry.Length <= 64_000_000 && entry.Length <= Math.Max(1, entry.CompressedLength) * 100 &&
                (expanded += entry.Length) <= 256_000_000, "media.signature");
        }
        Require(zip.GetEntry("[Content_Types].xml") != null && zip.GetEntry("_rels/.rels") != null, "media.signature");
        using var content = Found(zip.GetEntry("word/document.xml")).Open();
        using var xml = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 64_000_000, XmlResolver = null });
        xml.MoveToContent();
        Require(xml.LocalName == "document" && xml.NamespaceURI == "http://schemas.openxmlformats.org/wordprocessingml/2006/main", "media.signature");
        while (xml.Read()) { }
    }
}
