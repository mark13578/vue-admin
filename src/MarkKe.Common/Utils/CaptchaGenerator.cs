using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace MarkKe.Common.Utils;

/// <summary>
/// 純 C# 跨平台圖形驗證碼產生器（不依賴 GDI+ 或原生函式庫，適用 Windows 與 Linux Docker）
/// </summary>
public static class CaptchaGenerator
{
    private static readonly Dictionary<char, byte[]> Font5x7 = new()
    {
        ['0'] = [0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110],
        ['1'] = [0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110],
        ['2'] = [0b01110, 0b10001, 0b00001, 0b00010, 0b00100, 0b01000, 0b11111],
        ['3'] = [0b11110, 0b00001, 0b00001, 0b01110, 0b00001, 0b00001, 0b11110],
        ['4'] = [0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010],
        ['5'] = [0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110],
        ['6'] = [0b00110, 0b01000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110],
        ['7'] = [0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000],
        ['8'] = [0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110],
        ['9'] = [0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100],
        ['+'] = [0b00000, 0b00100, 0b00100, 0b11111, 0b00100, 0b00100, 0b00000],
        ['-'] = [0b00000, 0b00000, 0b00000, 0b11111, 0b00000, 0b00000, 0b00000],
        ['*'] = [0b00000, 0b10101, 0b01110, 0b11111, 0b01110, 0b10101, 0b00000],
        ['='] = [0b00000, 0b00000, 0b11111, 0b00000, 0b11111, 0b00000, 0b00000],
        ['?'] = [0b01110, 0b10001, 0b00001, 0b00010, 0b00100, 0b00000, 0b00100],
    };

    public static (string Code, string Base64Image) GenerateMathCaptcha()
    {
        int a = RandomNumberGenerator.GetInt32(1, 10);
        int b = RandomNumberGenerator.GetInt32(1, 10);
        int op = RandomNumberGenerator.GetInt32(0, 3);
        string expr;
        int result;
        switch (op)
        {
            case 0:
                expr = $"{a}+{b}=?";
                result = a + b;
                break;
            case 1:
                if (a < b) (a, b) = (b, a);
                expr = $"{a}-{b}=?";
                result = a - b;
                break;
            default:
                expr = $"{a}*{b}=?";
                result = a * b;
                break;
        }

        byte[] png = RenderPng(expr, 160, 60);
        return (result.ToString(), Convert.ToBase64String(png));
    }

    private static byte[] RenderPng(string text, int width, int height)
    {
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < pixels.Length; i += 3)
        {
            pixels[i] = 244;
            pixels[i + 1] = 247;
            pixels[i + 2] = 252;
        }

        // 干擾線
        for (int l = 0; l < 6; l++)
        {
            int x0 = RandomNumberGenerator.GetInt32(0, width);
            int y0 = RandomNumberGenerator.GetInt32(0, height);
            int x1 = RandomNumberGenerator.GetInt32(0, width);
            int y1 = RandomNumberGenerator.GetInt32(0, height);
            byte r = (byte)RandomNumberGenerator.GetInt32(150, 220);
            byte g = (byte)RandomNumberGenerator.GetInt32(150, 220);
            byte b = (byte)RandomNumberGenerator.GetInt32(150, 220);
            DrawLine(pixels, width, height, x0, y0, x1, y1, r, g, b);
        }

        // 繪製文字（放大 3x）
        const int scale = 3;
        int startX = Math.Max(8, (width - text.Length * 6 * scale) / 2);
        for (int cIdx = 0; cIdx < text.Length; cIdx++)
        {
            char ch = text[cIdx];
            if (!Font5x7.TryGetValue(ch, out var glyph)) continue;
            int offsetX = startX + cIdx * 6 * scale;
            int offsetY = (height - 7 * scale) / 2 + RandomNumberGenerator.GetInt32(-3, 4);
            byte cr = (byte)RandomNumberGenerator.GetInt32(20, 90);
            byte cg = (byte)RandomNumberGenerator.GetInt32(40, 120);
            byte cb = (byte)RandomNumberGenerator.GetInt32(100, 190);

            for (int row = 0; row < 7; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    if ((glyph[row] & (1 << (4 - col))) == 0) continue;
                    for (int sy = 0; sy < scale; sy++)
                    {
                        for (int sx = 0; sx < scale; sx++)
                        {
                            SetPixel(pixels, width, height, offsetX + col * scale + sx, offsetY + row * scale + sy, cr, cg, cb);
                        }
                    }
                }
            }
        }

        return EncodePng(pixels, width, height);
    }

    private static void SetPixel(byte[] pixels, int width, int height, int x, int y, byte r, byte g, byte b)
    {
        if (x < 0 || x >= width || y < 0 || y >= height) return;
        int idx = (y * width + x) * 3;
        pixels[idx] = r;
        pixels[idx + 1] = g;
        pixels[idx + 2] = b;
    }

    private static void DrawLine(byte[] pixels, int width, int height, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            SetPixel(pixels, width, height, x0, y0, r, g, b);
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private static byte[] EncodePng(byte[] rgb, int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]); // PNG signature

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR"u8, ihdr);

        byte[] raw = new byte[height * (1 + width * 3)];
        for (int y = 0; y < height; y++)
        {
            int dstRow = y * (1 + width * 3);
            raw[dstRow] = 0; // filter None
            Buffer.BlockCopy(rgb, y * width * 3, raw, dstRow + 1, width * 3);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }
        WriteChunk(ms, "IDAT"u8, compressed.ToArray());
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        stream.Write(lenBytes);
        stream.Write(type);
        stream.Write(data);

        uint crc = Crc32(type, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in type) crc = UpdateCrc(crc, b);
        foreach (byte b in data) crc = UpdateCrc(crc, b);
        return crc ^ 0xFFFFFFFF;
    }

    private static uint UpdateCrc(uint crc, byte b)
    {
        crc ^= b;
        for (int i = 0; i < 8; i++)
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        return crc;
    }
}
