using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace GoPrevis;

/// <summary>
/// Minimal spec-compliant 16-bit grayscale PNG writer (color type 0, bit depth 16, big-endian)
/// for lossless high-precision depth maps without external native imaging libraries.
/// </summary>
public static class Png16BitWriter
{
    static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    static readonly uint[] CrcTable = BuildCrcTable();

    public static void WriteGrayscale16(string path, int width, int height, ReadOnlySpan<ushort> pixels)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        if (pixels.Length != width * height) throw new ArgumentException("Pixel buffer length does not match width * height.");

        using var file = File.Create(path);
        file.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 16; // 16-bit depth
        ihdr[9] = 0;  // Grayscale
        ihdr[10] = 0; // Deflate compression
        ihdr[11] = 0; // Adaptive filtering
        ihdr[12] = 0; // Non-interlaced
        WriteChunk(file, "IHDR"u8, ihdr);

        byte[] compressed;
        using (var idat = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idat, CompressionLevel.Fastest, leaveOpen: true))
            {
                byte[] row = new byte[1 + width * 2];
                row[0] = 0; // Filter type 0 (None)
                for (int y = 0; y < height; y++)
                {
                    int srcRow = y * width;
                    for (int x = 0; x < width; x++)
                        BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + x * 2, 2), pixels[srcRow + x]);
                    zlib.Write(row);
                }
            }
            compressed = idat.ToArray();
        }

        WriteChunk(file, "IDAT"u8, compressed);
        WriteChunk(file, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        stream.Write(type);
        if (!data.IsEmpty) stream.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
            crc = CrcTable[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
