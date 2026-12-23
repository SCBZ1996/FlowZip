using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlowZip.Models;

namespace FlowZip.Views;

public partial class TextViewerView : UserControl
{
    private readonly string _filePath;
    private readonly string _displayTitle;
    private bool _isHexMode;
    private bool _wordWrap;
    private int _lastSearchIndex = -1;
    private const int MaxTextBytes = 4 * 1024 * 1024; // 4 MB safety cap
    private const int MaxHexBytes = 64 * 1024; // 64 KB hex preview

    public TextViewerView(string filePath, string? displayTitle = null, bool startInHex = false)
    {
        InitializeComponent();
        _filePath = filePath;
        _displayTitle = displayTitle ?? Path.GetFileName(filePath);
        _isHexMode = startInHex;
        LoadContent();
    }

    private void LoadContent()
    {
        try
        {
            var fi = new FileInfo(_filePath);
            PathText.Text = _displayTitle;

            if (_isHexMode)
            {
                ModeToggleBtn.Content = "📄 切换文本视图";
                byte[] buffer = ReadPrefixBytes(_filePath, MaxHexBytes, out bool truncated);
                ContentBox.Text = FormatHexDump(buffer, truncated);
                StatsText.Text = $"Hex 模式  |  文件大小: {FileEntryItem.FormatBytes(fi.Length)}" + (truncated ? " (仅展示前 64 KB)" : "");
            }
            else
            {
                ModeToggleBtn.Content = "🔢 切换十六进制 (Hex)";
                byte[] buffer = ReadPrefixBytes(_filePath, MaxTextBytes, out bool truncated);
                string text = DecodeSmart(buffer);
                if (truncated)
                    text += "\n\n--- [文件超过 4 MB，顺压已自动截断以保证流畅阅读] ---";
                ContentBox.Text = text;
                int lineCount = text.Split('\n').Length;
                StatsText.Text = $"文本模式  |  {lineCount} 行  |  {FileEntryItem.FormatBytes(fi.Length)}";
            }
        }
        catch (Exception ex)
        {
            ContentBox.Text = $"无法读取文件：{ex.Message}";
        }
    }

    private static byte[] ReadPrefixBytes(string path, int maxBytes, out bool truncated)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long len = fs.Length;
        truncated = len > maxBytes;
        int toRead = (int)Math.Min(len, maxBytes);
        byte[] buf = new byte[toRead];
        int read = 0;
        while (read < toRead)
        {
            int n = fs.Read(buf, read, toRead - read);
            if (n <= 0) break;
            read += n;
        }
        return buf;
    }

    private static string DecodeSmart(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        try
        {
            var strictUtf8 = new UTF8Encoding(false, true);
            return strictUtf8.GetString(bytes);
        }
        catch
        {
            return Encoding.Default.GetString(bytes);
        }
    }

    private static string FormatHexDump(byte[] bytes, bool truncated)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < bytes.Length; i += 16)
        {
            sb.Append($"{i:X8}  ");
            for (int j = 0; j < 16; j++)
            {
                if (i + j < bytes.Length)
                    sb.Append($"{bytes[i + j]:X2} ");
                else
                    sb.Append("   ");
                if (j == 7) sb.Append(' ');
            }
            sb.Append(" |");
            for (int j = 0; j < 16 && i + j < bytes.Length; j++)
            {
                byte b = bytes[i + j];
                sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
            }
            sb.AppendLine("|");
        }
        if (truncated)
            sb.AppendLine("\n--- [仅显示前 64 KB 十六进制数据] ---");
        return sb.ToString();
    }

    private void OnToggleHexClick(object sender, RoutedEventArgs e)
    {
        _isHexMode = !_isHexMode;
        LoadContent();
    }

    private void OnToggleWrapClick(object sender, RoutedEventArgs e)
    {
        _wordWrap = !_wordWrap;
        ContentBox.TextWrapping = _wordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        WrapToggleBtn.Content = _wordWrap ? "↩ 自动换行: 开" : "↩ 自动换行: 关";
    }

    private void OnFontDownClick(object sender, RoutedEventArgs e) =>
        ContentBox.FontSize = Math.Max(10, ContentBox.FontSize - 1);

    private void OnFontUpClick(object sender, RoutedEventArgs e) =>
        ContentBox.FontSize = Math.Min(28, ContentBox.FontSize + 1);

    private void OnCopyAllClick(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(ContentBox.Text);
    }

    private void OnFormatJsonClick(object sender, RoutedEventArgs e)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(ContentBox.Text);
            ContentBox.Text = System.Text.Json.JsonSerializer.Serialize(doc, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"当前内容不是有效 JSON：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnSearchKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            FindNext();
    }

    private void OnFindNextClick(object sender, RoutedEventArgs e) => FindNext();

    private void FindNext()
    {
        string query = SearchBox.Text;
        if (string.IsNullOrEmpty(query)) return;

        string text = ContentBox.Text;
        int start = (_lastSearchIndex + 1) >= text.Length ? 0 : _lastSearchIndex + 1;
        int idx = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
        if (idx < 0 && start > 0)
            idx = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);

        if (idx >= 0)
        {
            _lastSearchIndex = idx;
            ContentBox.Focus();
            ContentBox.Select(idx, query.Length);
            int line = ContentBox.GetLineIndexFromCharacterIndex(idx);
            ContentBox.ScrollToLine(line);
        }
    }
}
