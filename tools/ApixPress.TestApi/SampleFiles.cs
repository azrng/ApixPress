using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ApixPress.TestApi;

/// <summary>固定的内存样例，不读取本机文件；两个端点可以交叉验证下载内容。</summary>
internal static class SampleFiles
{
    public static readonly byte[] Pdf = CreatePdf();
    public static readonly byte[] Zip = CreateZip();

    private static byte[] CreatePdf()
    {
        // 文档只使用 ASCII，字符位置就是 PDF 交叉引用表需要的字节偏移。
        const string text = "BT /F1 22 Tf 64 730 Td (ApixPress - API test report) Tj ET\n";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {text.Length} >>\nstream\n{text}endstream"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var index = new StringBuilder($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        for (var i = 0; i < objects.Length; ++i)
        {
            index.Append(pdf.Length.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append(index).Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static byte[] CreateZip()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("report.pdf");
            entry.LastWriteTime = DateTimeOffset.UnixEpoch.AddYears(30);
            using var stream = entry.Open();
            stream.Write(Pdf);
        }
        return buffer.ToArray();
    }
}
