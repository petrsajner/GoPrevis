using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace GoPrevis;

/// <summary>
/// Writes the exported PNG frames without engine objects, so it can run on worker threads: 16-bit grayscale
/// (color type 0, big-endian) for precise depth maps and 8-bit RGB for the other passes.
/// </summary>
public static class Png16BitWriter
{
    static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    static readonly uint[] CrcTable = BuildCrcTable();

    public static void WriteGrayscale16(string path, int width, int height, ushort[] source)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        if (source.Length != width * height) throw new ArgumentException("Pixel buffer length does not match width * height.");

        Write(path, width, height, bitDepth: 16, colorType: 0, (zlib, y) =>
        {
            byte[] row = new byte[1 + width * 2];
            int srcRow = y * width;
            for (int x = 0; x < width; x++)
                BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + x * 2, 2), source[srcRow + x]);
            zlib.Write(row);
        });
    }

    /// <summary>Writes an 8-bit RGB image. Rows are stored as differences from the row above, which compresses renders well and fast.</summary>
    public static void WriteRgb8(string path, int width, int height, byte[] rgb)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "PNG dimensions must be positive.");
        int stride = checked(width * 3);
        if (rgb.Length != stride * height) throw new ArgumentException("Pixel buffer length does not match width * height * 3.");
        byte[] row = new byte[1 + stride];
        Write(path, width, height, bitDepth: 8, colorType: 2, (zlib, y) =>
        {
            var current = rgb.AsSpan(y * stride, stride);
            var target = row.AsSpan(1);
            if (y == 0) { row[0] = 0; current.CopyTo(target); }
            else
            {
                row[0] = 2; // Up
                var above = rgb.AsSpan((y - 1) * stride, stride);
                int x = 0;
                for (; x <= stride - Vector<byte>.Count; x += Vector<byte>.Count)
                    (new Vector<byte>(current[x..]) - new Vector<byte>(above[x..])).CopyTo(target[x..]);
                for (; x < stride; x++) target[x] = (byte)(current[x] - above[x]);
            }
            zlib.Write(row);
        });
    }

    static void Write(string path, int width, int height, byte bitDepth, byte colorType, Action<Stream, int> writeRow)
    {
        using var file = File.Create(path);
        file.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[10] = 0; // Deflate compression
        ihdr[11] = 0; // Adaptive filtering
        ihdr[12] = 0; // Non-interlaced
        WriteChunk(file, "IHDR"u8, ihdr);

        using (var idat = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idat, CompressionLevel.Fastest, leaveOpen: true))
                for (int y = 0; y < height; y++) writeRow(zlib, y);
            WriteChunk(file, "IDAT"u8, idat.GetBuffer().AsSpan(0, checked((int)idat.Length)));
        }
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
