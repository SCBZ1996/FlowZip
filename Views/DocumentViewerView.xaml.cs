using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;

namespace FlowZip.Views;

public partial class DocumentViewerView : UserControl
{
    public DocumentViewerView(string filePath)
    {
        InitializeComponent();
        TitleText.Text = $"📘 {Path.GetFileName(filePath)}（免装 Office 极速预览）";
        LoadDocAsync(filePath);
    }

    private async void LoadDocAsync(string path)
    {
        DocBox.Text = "正在解析文档内容...";
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string content = await FlowZip.Services.FlowScheduler.RunInteractiveAsync(() => ext switch
            {
                ".docx" => ExtractDocx(path),
                ".epub" => ExtractEpub(path),
                _ => ReadTextBounded(path, 2 * 1024 * 1024)
            });
            DocBox.Text = string.IsNullOrWhiteSpace(content) ? "（文档内容为空）" : content;
        }
        catch (Exception ex)
        {
            DocBox.Text = $"文档解析失败：{ex.Message}";
        }
    }

    private static string ReadTextBounded(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int len = (int)Math.Min(fs.Length, maxBytes);
        byte[] buf = new byte[len];
        int read = fs.Read(buf, 0, len);
        string text = Encoding.UTF8.GetString(buf, 0, read);
        if (fs.Length > maxBytes)
            text += $"\n\n... [文件过大，已安全截断前 {maxBytes / 1024 / 1024}MB 预览]";
        return text;
    }

    private static string ExtractDocx(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null) return "未找到 Word 正文节点。";

        using var s = entry.Open();
        var doc = XDocument.Load(s);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var sb = new StringBuilder();
        foreach (var p in doc.Descendants(w + "p"))
        {
            string line = string.Concat(p.Descendants(w + "t").Select(t => t.Value));
            sb.AppendLine(line);
        }
        return sb.ToString();
    }

    private static string ExtractEpub(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var htmlEntries = zip.Entries
            .Where(e => e.FullName.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase)
                     || e.FullName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                     || e.FullName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
            .Take(25)
            .ToList();

        var sb = new StringBuilder();
        foreach (var entry in htmlEntries)
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true);
            string html = reader.ReadToEnd();
            string stripped = Regex.Replace(html, "<style[\\s\\S]*?</style>|<script[\\s\\S]*?</script>", "", RegexOptions.IgnoreCase);
            stripped = Regex.Replace(stripped, "</(p|div|h[1-6]|li|br)>", "\n", RegexOptions.IgnoreCase);
            stripped = Regex.Replace(stripped, "<[^>]+>", "");
            stripped = WebUtility.HtmlDecode(stripped).Trim();
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                sb.AppendLine($"═══ {Path.GetFileName(entry.FullName)} ═══");
                sb.AppendLine(stripped);
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    private void OnFontDownClick(object sender, RoutedEventArgs e) => DocBox.FontSize = Math.Max(11, DocBox.FontSize - 1);
    private void OnFontUpClick(object sender, RoutedEventArgs e) => DocBox.FontSize = Math.Min(28, DocBox.FontSize + 1);
    private void OnCopyClick(object sender, RoutedEventArgs e) => System.Windows.Clipboard.SetText(DocBox.Text);
}
