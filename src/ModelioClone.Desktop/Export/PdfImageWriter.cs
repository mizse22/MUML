using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ModelioClone.Desktop.Export;

public static class PdfImageWriter
{
    public static void SaveRgbaAsPdf(
        string filePath,
        byte[] rgbaPixels,
        int pixelWidth,
        int pixelHeight,
        int rowBytes,
        double logicalWidth,
        double logicalHeight)
    {
        var rgb = new byte[pixelWidth * pixelHeight * 3];
        var dst = 0;

        for (int y = 0; y < pixelHeight; y++)
        {
            var rowStart = y * rowBytes;
            for (int x = 0; x < pixelWidth; x++)
            {
                var i = rowStart + x * 4;
                var r = rgbaPixels[i];
                var g = rgbaPixels[i + 1];
                var b = rgbaPixels[i + 2];
                var a = rgbaPixels[i + 3];

                if (a < 255)
                {
                    var inv = 255 - a;
                    r = (byte)((r * a + 255 * inv) / 255);
                    g = (byte)((g * a + 255 * inv) / 255);
                    b = (byte)((b * a + 255 * inv) / 255);
                }

                rgb[dst++] = r;
                rgb[dst++] = g;
                rgb[dst++] = b;
            }
        }

        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(rgb, 0, rgb.Length);
            compressed = ms.ToArray();
        }

        var pageW = (logicalWidth * 72.0 / 96.0).ToString("0.##", CultureInfo.InvariantCulture);
        var pageH = (logicalHeight * 72.0 / 96.0).ToString("0.##", CultureInfo.InvariantCulture);
        var contentBytes = Encoding.ASCII.GetBytes($"q\n{pageW} 0 0 {pageH} 0 0 cm\n/Im0 Do\nQ\n");

        using var fs = File.Create(filePath);
        var offsets = new List<long> { 0 };

        void WriteAscii(string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s);
            fs.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        offsets.Add(fs.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        offsets.Add(fs.Position);
        WriteAscii("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        offsets.Add(fs.Position);
        WriteAscii($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pageW} {pageH}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");

        offsets.Add(fs.Position);
        WriteAscii($"4 0 obj\n<< /Type /XObject /Subtype /Image /Width {pixelWidth} /Height {pixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
        fs.Write(compressed, 0, compressed.Length);
        WriteAscii("\nendstream\nendobj\n");

        offsets.Add(fs.Position);
        WriteAscii($"5 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
        fs.Write(contentBytes, 0, contentBytes.Length);
        WriteAscii("endstream\nendobj\n");

        var xrefPos = fs.Position;
        WriteAscii($"xref\n0 {offsets.Count}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            WriteAscii($"{offsets[i]:D10} 00000 n \n");

        WriteAscii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }
}