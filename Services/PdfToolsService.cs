using System.IO;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace FlowZip.Services;

public static class PdfToolsService
{
    public static int GetPageCount(string pdfPath)
    {
        using var doc = PdfReader.Open(pdfPath, PdfDocumentOpenMode.InformationOnly);
        return doc.PageCount;
    }

    public static string MergePdfs(IEnumerable<string> inputPaths, string outputPdfPath)
    {
        using var outDoc = new PdfDocument();
        foreach (string path in inputPaths.Where(File.Exists))
        {
            using var inDoc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            for (int i = 0; i < inDoc.PageCount; i++)
                outDoc.AddPage(inDoc.Pages[i]);
        }
        if (outDoc.PageCount == 0)
            throw new InvalidOperationException("没有可合并的 PDF 页面。");
        outDoc.Save(outputPdfPath);
        return outputPdfPath;
    }

    /// <summary>
    /// Extracts pages specified like "1-3,5,8-10" (1-based) into a new PDF.
    /// </summary>
    public static string ExtractPages(string inputPdfPath, string pageRangeExpr, string outputPdfPath)
    {
        using var inDoc = PdfReader.Open(inputPdfPath, PdfDocumentOpenMode.Import);
        var pages = ParsePageRange(pageRangeExpr, inDoc.PageCount);
        if (pages.Count == 0)
            throw new ArgumentException("页码范围无效，请输入如 1-3,5 的格式。");

        using var outDoc = new PdfDocument();
        foreach (int p in pages)
            outDoc.AddPage(inDoc.Pages[p - 1]);

        outDoc.Save(outputPdfPath);
        return outputPdfPath;
    }

    public static int SplitToSinglePages(string inputPdfPath, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        using var inDoc = PdfReader.Open(inputPdfPath, PdfDocumentOpenMode.Import);
        for (int i = 0; i < inDoc.PageCount; i++)
        {
            using var single = new PdfDocument();
            single.AddPage(inDoc.Pages[i]);
            single.Save(Path.Combine(outputDir, $"{baseName}_page_{i + 1:D3}.pdf"));
        }
        return inDoc.PageCount;
    }

    public static string RotateAllPages(string inputPdfPath, int degrees, string outputPdfPath)
    {
        using var doc = PdfReader.Open(inputPdfPath, PdfDocumentOpenMode.Modify);
        foreach (var page in doc.Pages)
            page.Rotate = (page.Rotate + degrees) % 360;
        doc.Save(outputPdfPath);
        return outputPdfPath;
    }

    public static string AddWatermark(string inputPdfPath, string watermarkText, string outputPdfPath)
    {
        using var doc = PdfReader.Open(inputPdfPath, PdfDocumentOpenMode.Modify);
        var font = new XFont("Arial", 36, XFontStyle.Bold);
        var brush = new XSolidBrush(XColor.FromArgb(65, 180, 40, 40));

        foreach (var page in doc.Pages)
        {
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double cx = page.Width.Point / 2.0;
            double cy = page.Height.Point / 2.0;
            gfx.TranslateTransform(cx, cy);
            gfx.RotateTransform(-40);
            gfx.DrawString(watermarkText, font, brush, new XPoint(0, 0), XStringFormats.Center);
        }
        doc.Save(outputPdfPath);
        return outputPdfPath;
    }

    public static string EncryptPdf(string inputPdfPath, string password, string outputPdfPath)
    {
        using var doc = PdfReader.Open(inputPdfPath, PdfDocumentOpenMode.Modify);
        doc.SecuritySettings.UserPassword = password;
        doc.SecuritySettings.OwnerPassword = password;
        doc.SecuritySettings.PermitPrint = true;
        doc.SecuritySettings.PermitModifyDocument = false;
        doc.Save(outputPdfPath);
        return outputPdfPath;
    }

    private static List<int> ParsePageRange(string expr, int maxPage)
    {
        var result = new List<int>();
        foreach (string part in expr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Contains('-'))
            {
                var bounds = part.Split('-', StringSplitOptions.RemoveEmptyEntries);
                if (bounds.Length == 2 && int.TryParse(bounds[0], out int s) && int.TryParse(bounds[1], out int e))
                {
                    for (int i = Math.Max(1, s); i <= Math.Min(maxPage, e); i++)
                        result.Add(i);
                }
            }
            else if (int.TryParse(part, out int single) && single >= 1 && single <= maxPage)
            {
                result.Add(single);
            }
        }
        return result;
    }
}
