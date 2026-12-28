using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using FlowZip.Models;

namespace FlowZip.Services;

public class DiffLineItem
{
    public string Prefix { get; set; } = " ";
    public string LeftLineNo { get; set; } = string.Empty;
    public string RightLineNo { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string RowBgHex { get; set; } = "Transparent";
}

public class SideBySideDiffRow
{
    public string Kind { get; set; } = "same"; // "same" | "changed" | "added" | "removed"
    public string Marker { get; set; } = " ";  // " " | "≠" | "+" | "-"
    public string MarkerColorHex { get; set; } = "#64748B";
    public string LeftLineNo { get; set; } = string.Empty;
    public string LeftText { get; set; } = string.Empty;
    public string LeftBgHex { get; set; } = "Transparent";
    public string RightLineNo { get; set; } = string.Empty;
    public string RightText { get; set; } = string.Empty;
    public string RightBgHex { get; set; } = "Transparent";
    public bool IsDiff => Kind != "same";
}

public class FolderDiffItem
{
    public string RelativePath { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Kind { get; set; } = "same"; // "same" | "diff" | "left" | "right"
    public string LeftFullPath { get; set; } = string.Empty;
    public string RightFullPath { get; set; } = string.Empty;
    public string LeftSizeText { get; set; } = "-";
    public string RightSizeText { get; set; } = "-";
    public string LeftModifiedText { get; set; } = "-";
    public string RightModifiedText { get; set; } = "-";
    public bool IsSelected { get; set; }
}

public class HexDiffRow
{
    public string OffsetHex { get; set; } = string.Empty;
    public string LeftHex { get; set; } = string.Empty;
    public string RightHex { get; set; } = string.Empty;
    public string LeftAscii { get; set; } = string.Empty;
    public string RightAscii { get; set; } = string.Empty;
    public bool IsDiff { get; set; }
    public string RowBgHex => IsDiff ? "#42DC2626" : "Transparent";
    public string TextColorHex => IsDiff ? "#FCA5A5" : "#CBD5E1";
}

public static class DiffService
{
    private static bool LinesEqual(string a, string b, bool ignoreWhitespace, bool ignoreCase)
    {
        if (ignoreWhitespace)
        {
            a = NormalizeWhitespace(a);
            b = NormalizeWhitespace(b);
        }
        return string.Equals(a, b, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static string NormalizeWhitespace(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        bool inWs = false;
        foreach (char c in s.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                if (!inWs) { sb.Append(' '); inWs = true; }
            }
            else
            {
                sb.Append(c);
                inWs = false;
            }
        }
        return sb.ToString();
    }

    public static List<DiffLineItem> DiffTextFiles(string leftPath, string rightPath, out int added, out int removed)
    {
        var side = DiffTextSideBySide(leftPath, rightPath, ignoreWhitespace: false, ignoreCase: false, out added, out removed, out int changed);
        var flat = new List<DiffLineItem>(side.Count + changed);
        foreach (var row in side)
        {
            if (row.Kind == "same")
            {
                flat.Add(new DiffLineItem { Prefix = " ", LeftLineNo = row.LeftLineNo, RightLineNo = row.RightLineNo, Content = row.LeftText, RowBgHex = "Transparent" });
            }
            else if (row.Kind == "removed")
            {
                flat.Add(new DiffLineItem { Prefix = "-", LeftLineNo = row.LeftLineNo, RightLineNo = "", Content = row.LeftText, RowBgHex = "#38EF4444" });
            }
            else if (row.Kind == "added")
            {
                flat.Add(new DiffLineItem { Prefix = "+", LeftLineNo = "", RightLineNo = row.RightLineNo, Content = row.RightText, RowBgHex = "#3810B981" });
            }
            else
            {
                flat.Add(new DiffLineItem { Prefix = "-", LeftLineNo = row.LeftLineNo, RightLineNo = "", Content = row.LeftText, RowBgHex = "#38EF4444" });
                flat.Add(new DiffLineItem { Prefix = "+", LeftLineNo = "", RightLineNo = row.RightLineNo, Content = row.RightText, RowBgHex = "#3810B981" });
            }
        }
        return flat;
    }

    /// <summary>
    /// Beyond Compare style Side-by-Side Diff with prefix/suffix fast-path, ignore-whitespace/case,
    /// and intelligent pairing of consecutive removed+added lines into Modified (≠) rows.
    /// </summary>
    public static List<SideBySideDiffRow> DiffTextSideBySide(
        string leftPath,
        string rightPath,
        bool ignoreWhitespace,
        bool ignoreCase,
        out int added,
        out int removed,
        out int changed)
    {
        string[] a = File.ReadLines(leftPath).Take(3500).ToArray();
        string[] b = File.ReadLines(rightPath).Take(3500).ToArray();
        added = 0;
        removed = 0;
        changed = 0;

        int prefix = 0;
        int minLen = Math.Min(a.Length, b.Length);
        while (prefix < minLen && LinesEqual(a[prefix], b[prefix], ignoreWhitespace, ignoreCase))
            prefix++;

        int suffix = 0;
        while (suffix < minLen - prefix &&
               LinesEqual(a[a.Length - 1 - suffix], b[b.Length - 1 - suffix], ignoreWhitespace, ignoreCase))
            suffix++;

        var result = new List<SideBySideDiffRow>(Math.Max(a.Length, b.Length));
        for (int i = 0; i < prefix; i++)
        {
            result.Add(new SideBySideDiffRow
            {
                Kind = "same", Marker = " ",
                LeftLineNo = (i + 1).ToString(), LeftText = a[i],
                RightLineNo = (i + 1).ToString(), RightText = b[i]
            });
        }

        int m = a.Length - prefix - suffix;
        int n = b.Length - prefix - suffix;
        int[,] dp = new int[m + 1, n + 1];

        for (int i = m - 1; i >= 0; i--)
        {
            for (int j = n - 1; j >= 0; j--)
            {
                dp[i, j] = LinesEqual(a[prefix + i], b[prefix + j], ignoreWhitespace, ignoreCase)
                    ? dp[i + 1, j + 1] + 1
                    : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            }
        }

        // Collect raw ops in the middle region, then pair consecutive removed/added into Side-by-Side Modified rows
        var pendingLeft = new List<(int LineNo, string Text)>();
        var pendingRight = new List<(int LineNo, string Text)>();

        void FlushPending(ref int addCnt, ref int remCnt, ref int chgCnt)
        {
            int pair = Math.Min(pendingLeft.Count, pendingRight.Count);
            for (int k = 0; k < pair; k++)
            {
                result.Add(new SideBySideDiffRow
                {
                    Kind = "changed", Marker = "≠", MarkerColorHex = "#F59E0B",
                    LeftLineNo = pendingLeft[k].LineNo.ToString(), LeftText = pendingLeft[k].Text, LeftBgHex = "#33EF4444",
                    RightLineNo = pendingRight[k].LineNo.ToString(), RightText = pendingRight[k].Text, RightBgHex = "#3310B981"
                });
                chgCnt++; addCnt++; remCnt++;
            }
            for (int k = pair; k < pendingLeft.Count; k++)
            {
                result.Add(new SideBySideDiffRow
                {
                    Kind = "removed", Marker = "-", MarkerColorHex = "#F43F5E",
                    LeftLineNo = pendingLeft[k].LineNo.ToString(), LeftText = pendingLeft[k].Text, LeftBgHex = "#38EF4444",
                    RightLineNo = "", RightText = "", RightBgHex = "#18FFFFFF"
                });
                remCnt++;
            }
            for (int k = pair; k < pendingRight.Count; k++)
            {
                result.Add(new SideBySideDiffRow
                {
                    Kind = "added", Marker = "+", MarkerColorHex = "#10B981",
                    LeftLineNo = "", LeftText = "", LeftBgHex = "#18FFFFFF",
                    RightLineNo = pendingRight[k].LineNo.ToString(), RightText = pendingRight[k].Text, RightBgHex = "#3810B981"
                });
                addCnt++;
            }
            pendingLeft.Clear();
            pendingRight.Clear();
        }

        int x = 0, y = 0;
        while (x < m && y < n)
        {
            if (LinesEqual(a[prefix + x], b[prefix + y], ignoreWhitespace, ignoreCase))
            {
                FlushPending(ref added, ref removed, ref changed);
                result.Add(new SideBySideDiffRow
                {
                    Kind = "same", Marker = " ",
                    LeftLineNo = (prefix + x + 1).ToString(), LeftText = a[prefix + x],
                    RightLineNo = (prefix + y + 1).ToString(), RightText = b[prefix + y]
                });
                x++; y++;
            }
            else if (dp[x + 1, y] >= dp[x, y + 1])
            {
                pendingLeft.Add((prefix + x + 1, a[prefix + x]));
                x++;
            }
            else
            {
                pendingRight.Add((prefix + y + 1, b[prefix + y]));
                y++;
            }
        }
        while (x < m) { pendingLeft.Add((prefix + x + 1, a[prefix + x])); x++; }
        while (y < n) { pendingRight.Add((prefix + y + 1, b[prefix + y])); y++; }
        FlushPending(ref added, ref removed, ref changed);

        for (int s = 0; s < suffix; s++)
        {
            int ai = a.Length - suffix + s;
            int bi = b.Length - suffix + s;
            result.Add(new SideBySideDiffRow
            {
                Kind = "same", Marker = " ",
                LeftLineNo = (ai + 1).ToString(), LeftText = a[ai],
                RightLineNo = (bi + 1).ToString(), RightText = b[bi]
            });
        }

        return result;
    }

    public static void ExportDiffHtmlReport(string leftPath, string rightPath, IEnumerable<SideBySideDiffRow> rows, string outputHtmlPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'><title>顺压 FlowZip 对比报告</title>");
        sb.AppendLine("<style>body{background:#0b101d;color:#e2e8f0;font-family:Consolas,Microsoft YaHei UI,monospace;margin:20px;font-size:13px}");
        sb.AppendLine("h2{color:#38bdf8;margin:0 0 8px}table{width:100%;border-collapse:collapse;table-layout:fixed}th,td{border:1px solid #1e293b;padding:4px 8px;vertical-align:top;white-space:pre-wrap;word-break:break-all}");
        sb.AppendLine("th{background:#162033;color:#93c5fd}.ln{width:46px;color:#64748b;text-align:right}.mk{width:28px;text-align:center;font-weight:700}");
        sb.AppendLine(".rem{background:#3b1320}.add{background:#0d3326}.chg-l{background:#3b1d14}.chg-r{background:#0d3326}</style></head><body>");
        sb.AppendLine($"<h2>⚖️ 顺压 FlowZip 文件对比报告</h2><p>左侧：{WebUtility.HtmlEncode(leftPath)}<br>右侧：{WebUtility.HtmlEncode(rightPath)}</p>");
        sb.AppendLine("<table><tr><th class='ln'>行</th><th>左侧基准文件</th><th class='mk'>±</th><th class='ln'>行</th><th>右侧对比文件</th></tr>");
        foreach (var r in rows)
        {
            string lCls = r.Kind == "removed" ? "rem" : r.Kind == "changed" ? "chg-l" : "";
            string rCls = r.Kind == "added" ? "add" : r.Kind == "changed" ? "chg-r" : "";
            sb.AppendLine($"<tr><td class='ln'>{r.LeftLineNo}</td><td class='{lCls}'>{WebUtility.HtmlEncode(r.LeftText)}</td><td class='mk'>{r.Marker}</td><td class='ln'>{r.RightLineNo}</td><td class='{rCls}'>{WebUtility.HtmlEncode(r.RightText)}</td></tr>");
        }
        sb.AppendLine("</table></body></html>");
        File.WriteAllText(outputHtmlPath, sb.ToString(), new UTF8Encoding(false));
    }

    public static List<FolderDiffItem> DiffFolders(string leftDir, string rightDir)
    {
        var leftMap = Directory.EnumerateFiles(leftDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(leftDir, f), f => f, StringComparer.OrdinalIgnoreCase);
        var rightMap = Directory.EnumerateFiles(rightDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(rightDir, f), f => f, StringComparer.OrdinalIgnoreCase);

        var allKeys = leftMap.Keys.Union(rightMap.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        var results = new List<FolderDiffItem>();
        foreach (string rel in allKeys)
        {
            bool inL = leftMap.TryGetValue(rel, out string? lf);
            bool inR = rightMap.TryGetValue(rel, out string? rf);
            FileInfo? lfi = inL ? new FileInfo(lf!) : null;
            FileInfo? rfi = inR ? new FileInfo(rf!) : null;

            if (inL && !inR)
            {
                results.Add(new FolderDiffItem
                {
                    RelativePath = rel, Status = "⬅ 仅左侧存在", Kind = "left",
                    LeftFullPath = lf!, LeftSizeText = FileEntryItem.FormatBytes(lfi!.Length),
                    LeftModifiedText = lfi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                });
            }
            else if (!inL && inR)
            {
                results.Add(new FolderDiffItem
                {
                    RelativePath = rel, Status = "➡ 仅右侧存在", Kind = "right",
                    RightFullPath = rf!, RightSizeText = FileEntryItem.FormatBytes(rfi!.Length),
                    RightModifiedText = rfi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                });
            }
            else
            {
                bool same = FilesHaveSameContent(lf!, rf!);
                results.Add(new FolderDiffItem
                {
                    RelativePath = rel,
                    Status = same ? "✅ 完全一致" : "⚠️ 内容不同",
                    Kind = same ? "same" : "diff",
                    LeftFullPath = lf!,
                    RightFullPath = rf!,
                    LeftSizeText = FileEntryItem.FormatBytes(lfi!.Length),
                    RightSizeText = FileEntryItem.FormatBytes(rfi!.Length),
                    LeftModifiedText = lfi.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                    RightModifiedText = rfi.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
                });
            }
        }
        return results;
    }

    public static int SyncFolderItems(IEnumerable<FolderDiffItem> items, string leftDir, string rightDir, bool leftToRight)
    {
        int copied = 0;
        foreach (var item in items)
        {
            string src = leftToRight ? item.LeftFullPath : item.RightFullPath;
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) continue;
            string destRoot = leftToRight ? rightDir : leftDir;
            string dest = Path.Combine(destRoot, item.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest, overwrite: true);
            copied++;
        }
        return copied;
    }

    public static List<HexDiffRow> DiffBinaryHex(string leftPath, string rightPath, int maxBytes = 256 * 1024)
    {
        byte[] a = ReadPrefixBytes(leftPath, maxBytes);
        byte[] b = ReadPrefixBytes(rightPath, maxBytes);
        int maxLen = Math.Max(a.Length, b.Length);
        var rows = new List<HexDiffRow>((maxLen + 15) / 16);

        for (int off = 0; off < maxLen; off += 16)
        {
            var lh = new StringBuilder(48);
            var rh = new StringBuilder(48);
            var la = new StringBuilder(16);
            var ra = new StringBuilder(16);
            bool diff = false;

            for (int i = 0; i < 16; i++)
            {
                int idx = off + i;
                bool hasL = idx < a.Length;
                bool hasR = idx < b.Length;
                if (hasL != hasR || (hasL && a[idx] != b[idx])) diff = true;

                lh.Append(hasL ? $"{a[idx]:X2} " : "   ");
                rh.Append(hasR ? $"{b[idx]:X2} " : "   ");
                la.Append(hasL ? (a[idx] >= 32 && a[idx] <= 126 ? (char)a[idx] : '.') : ' ');
                ra.Append(hasR ? (b[idx] >= 32 && b[idx] <= 126 ? (char)b[idx] : '.') : ' ');
            }

            rows.Add(new HexDiffRow
            {
                OffsetHex = $"{off:X8}",
                LeftHex = lh.ToString().TrimEnd(),
                RightHex = rh.ToString().TrimEnd(),
                LeftAscii = la.ToString(),
                RightAscii = ra.ToString(),
                IsDiff = diff
            });
        }
        return rows;
    }

    private static byte[] ReadPrefixBytes(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        int len = (int)Math.Min(fs.Length, maxBytes);
        byte[] buf = new byte[len];
        int total = 0;
        while (total < len)
        {
            int r = fs.Read(buf, total, len - total);
            if (r <= 0) break;
            total += r;
        }
        return total == len ? buf : buf[..total];
    }

    private static bool FilesHaveSameContent(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;

        using var sha = SHA256.Create();
        using var s1 = File.OpenRead(a);
        byte[] h1 = sha.ComputeHash(s1);
        using var s2 = File.OpenRead(b);
        byte[] h2 = sha.ComputeHash(s2);
        return h1.SequenceEqual(h2);
    }
}
