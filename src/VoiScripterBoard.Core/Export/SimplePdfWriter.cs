using System.Globalization;
using System.Text;

namespace VoiScripterBoard.Core.Export;

/// <summary>JPEG 画像を1ページずつ貼った PDF を書く（絵コンテシート用）。</summary>
public static class SimplePdfWriter
{
    /// <summary>A4 縦（ポイント）。</summary>
    public const double A4Width = 595.28;
    public const double A4Height = 841.89;

    public sealed record Page(byte[] Jpeg, int PixelWidth, int PixelHeight);

    public static void Write(string path, IReadOnlyList<Page> pages, string title, double pageWidth = A4Width, double pageHeight = A4Height)
    {
        if (pages.Count == 0) throw new ArgumentException("ページがありません。", nameof(pages));
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            Write(fs, pages, title, pageWidth, pageHeight);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static void Write(Stream stream, IReadOnlyList<Page> pages, string title, double pageWidth = A4Width, double pageHeight = A4Height)
    {
        var offsets = new List<long>();
        var w = new PdfStream(stream);
        w.Ascii("%PDF-1.4\n%âãÏÓ\n");

        // 1: Catalog, 2: Pages, 3: Info, ページごとに Page / Contents / Image の3オブジェクト
        var n = pages.Count;
        int PageObj(int i) => 4 + i * 3;
        var kids = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{PageObj(i)} 0 R"));
        var pw = Fmt(pageWidth);
        var ph = Fmt(pageHeight);

        void Begin(int id)
        {
            while (offsets.Count < id) offsets.Add(0);
            offsets[id - 1] = w.Position;
            w.Ascii($"{id} 0 obj\n");
        }

        Begin(1);
        w.Ascii("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Begin(2);
        w.Ascii($"<< /Type /Pages /Kids [{kids}] /Count {n} >>\nendobj\n");
        Begin(3);
        w.Ascii($"<< /Title {Utf16Text(title)} /Producer (VoiScripterBoard) >>\nendobj\n");

        for (var i = 0; i < n; i++)
        {
            var p = pages[i];
            var pageId = PageObj(i);
            var contentId = pageId + 1;
            var imageId = pageId + 2;

            // 余白なしでページ全体に貼る（縦横比は呼び出し側で合わせる）
            var content = Encoding.ASCII.GetBytes($"q {pw} 0 0 {ph} 0 0 cm /Im0 Do Q\n");

            Begin(pageId);
            w.Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pw} {ph}] /Resources << /XObject << /Im0 {imageId} 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");
            Begin(contentId);
            w.Ascii($"<< /Length {content.Length} >>\nstream\n");
            w.Bytes(content);
            w.Ascii("endstream\nendobj\n");
            Begin(imageId);
            w.Ascii($"<< /Type /XObject /Subtype /Image /Width {p.PixelWidth} /Height {p.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {p.Jpeg.Length} >>\nstream\n");
            w.Bytes(p.Jpeg);
            w.Ascii("\nendstream\nendobj\n");
        }

        var xref = w.Position;
        w.Ascii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) w.Ascii($"{o:D10} 00000 n \n");
        w.Ascii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>日本語のタイトルを UTF-16BE の16進文字列にする。</summary>
    private static string Utf16Text(string s)
    {
        var bytes = Encoding.BigEndianUnicode.GetBytes(s);
        return "<FEFF" + Convert.ToHexString(bytes) + ">";
    }

    private sealed class PdfStream(Stream inner)
    {
        public long Position { get; private set; }

        public void Ascii(string s) => Bytes(Encoding.Latin1.GetBytes(s));

        public void Bytes(byte[] b)
        {
            inner.Write(b, 0, b.Length);
            Position += b.Length;
        }
    }
}
