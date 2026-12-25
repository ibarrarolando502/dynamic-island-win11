using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Island.Convert.Pdf;

/// <summary>Картинка для страницы: готовый JPEG или точки RGB подряд.</summary>
/// <param name="IsGray">JPEG без цвета.</param>
public sealed record PdfImage(byte[] Data, bool IsJpeg, int Width, int Height, bool IsGray = false);

/// <summary>Складывает картинки в PDF, каждую на свою страницу. JPEG ложится как есть, без потери качества.</summary>
public sealed class PdfWriter : IDisposable
{
    readonly Stream _file;
    readonly List<long> _places = [];
    readonly List<int> _pages = [];
    long _position;

    public PdfWriter(Stream file)
    {
        _file = file;
        Write("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n");
        _places.Add(0); // нулевого объекта не бывает
        _places.Add(0); // оглавление и список страниц пишутся последними, а номера у них известны заранее
        _places.Add(0);
    }

    /// <summary>Лист становится такой же формы, как картинка, и не больше А4: ни полей, ни обрезанных краёв.</summary>
    public void Add(PdfImage image)
    {
        const double shortSide = 595.28, longSide = 841.89;
        double scale = Math.Min((image.Width > image.Height ? longSide : shortSide) / image.Width, (image.Width > image.Height ? shortSide : longSide) / image.Height);
        double width = image.Width * scale, height = image.Height * scale;
        string size = string.Create(CultureInfo.InvariantCulture, $"{width:0.##} {height:0.##}"), draw = string.Create(CultureInfo.InvariantCulture, $"q {width:0.##} 0 0 {height:0.##} 0 0 cm /I Do Q");

        int picture = Begin();
        string info = $"/Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /BitsPerComponent 8 /ColorSpace /{(image.IsGray ? "DeviceGray" : "DeviceRGB")}";
        if (image.IsJpeg) Stream($"{info} /Filter /DCTDecode", image.Data);
        else Stream($"{info} /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /Columns {image.Width} >>", Pack(image));
        int content = Begin();
        Stream("", Encoding.ASCII.GetBytes(draw));
        _pages.Add(Begin());
        Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {size}] /Resources << /XObject << /I {picture} 0 R >> >> /Contents {content} 0 R >>\nendobj\n");
    }

    /// <summary>Каждая точка записана как разница с соседней сверху или слева: смотря что короче.</summary>
    public static byte[] Pack(PdfImage image)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            int row = image.Width * 3;
            byte[] left = new byte[row + 1], up = new byte[row + 1];
            (left[0], up[0]) = (1, 2);
            for (int y = 0; y < image.Height; y++)
            {
                long leftSum = 0, upSum = 0;
                for (int x = 0; x < row; x++)
                {
                    int at = y * row + x, value = image.Data[at];
                    left[x + 1] = (byte)(value - (x >= 3 ? image.Data[at - 3] : 0));
                    up[x + 1] = (byte)(value - (y > 0 ? image.Data[at - row] : 0));
                    leftSum += Math.Abs((int)(sbyte)left[x + 1]);
                    upSum += Math.Abs((int)(sbyte)up[x + 1]);
                }
                zip.Write(leftSum <= upSum ? left : up);
            }
        }
        return packed.ToArray();
    }

    int Begin()
    {
        _places.Add(_position);
        Write($"{_places.Count - 1} 0 obj\n");
        return _places.Count - 1;
    }

    void Stream(string info, byte[] data)
    {
        Write($"<< {info} /Length {data.Length} >>\nstream\n");
        _file.Write(data);
        _position += data.Length;
        Write("\nendstream\nendobj\n");
    }

    void Write(string text)
    {
        byte[] bytes = Encoding.Latin1.GetBytes(text);
        _file.Write(bytes);
        _position += bytes.Length;
    }

    public void Dispose()
    {
        _places[1] = _position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        _places[2] = _position;
        Write($"2 0 obj\n<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select(page => $"{page} 0 R"))}] >>\nendobj\n");
        long table = _position;
        Write($"xref\n0 {_places.Count}\n0000000000 65535 f \n");
        foreach (long place in _places.Skip(1)) Write($"{place:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {_places.Count} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
    }
}
