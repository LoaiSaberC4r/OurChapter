using System.Buffers.Binary;
using System.IO.Compression;

namespace OurChapter.Infrastructure.Media;

// Catalog artwork is deliberately a small, static PNG without embedded metadata,
// animations, external references or an unbounded decode. Never transcode user originals.
internal static class CatalogArtwork
{
    private static void Check(bool ok) => Require(ok, "category.style");

    public static async Task Verify(string uri, Processor scanner, CancellationToken ct)
    {
        var png = Convert.FromBase64String(uri["data:image/png;base64,".Length..]);
        try { Decode(png); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        { throw new Rule("category.style"); }
        using var source = new MemoryStream(png, false);
        await scanner.Scan(source, ct);
    }

    private static void Decode(ReadOnlySpan<byte> png)
    {
        // CategoryStyle has already checked the signature and the encoded byte limit.
        png = png[8..];
        int width = 0, height = 0, channels = 0;
        using var pixels = new MemoryStream();
        while (true)
        {
            Check(png.Length >= 12);
            var length = BinaryPrimitives.ReadInt32BigEndian(png);
            Check(length >= 0 && length <= png.Length - 12);
            var kind = png.Slice(4, 4);
            var data = png.Slice(8, length);
            // PNG CRC-32 covers the chunk type and payload, excluding its length.
            uint crc = uint.MaxValue;
            foreach (var value in png.Slice(4, length + 4))
            {
                crc ^= value;
                for (int i = 0; i < 8; i++)
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            Check(~crc == BinaryPrimitives.ReadUInt32BigEndian(png[(length + 8)..]));
            png = png[(length + 12)..];
            if (kind.SequenceEqual("IHDR"u8))
            {
                Check(width == 0 && length == 13);
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                Check(width is > 0 and <= 1024 && height is > 0 and <= 1024 && data[8] == 8 &&
                    data[10] == 0 && data[11] == 0 && data[12] == 0);
                channels = data[9] switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new Rule("category.style") };
            }
            else if (kind.SequenceEqual("IDAT"u8))
            {
                Check(width > 0);
                pixels.Write(data);
            }
            else
            {
                Check(kind.SequenceEqual("IEND"u8) && length == 0 && png.IsEmpty && pixels.Length > 0);
                break;
            }
        }
        pixels.Position = 0;
        using var decoded = new ZLibStream(pixels, CompressionMode.Decompress);
        var row = new byte[width * channels + 1];
        for (var i = 0; i < height; i++)
        {
            decoded.ReadExactly(row);
            Check(row[0] <= 4);
        }
        Check(decoded.ReadByte() == -1);
    }
}
