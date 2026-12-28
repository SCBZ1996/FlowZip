using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace FlowZip.Services;

public class TableSheetData
{
    public string SheetName { get; set; } = "Sheet1";
    public List<string> Headers { get; set; } = new();
    public List<string[]> Rows { get; set; } = new();
}

public class CellDiffDetail
{
    public string ColumnName { get; set; } = string.Empty;
    public string LeftValue { get; set; } = string.Empty;
    public string RightValue { get; set; } = string.Empty;
    public string Status { get; set; } = "≠ 不同";
}

public class TableDiffRow
{
    public string Kind { get; set; } = "same"; // "same" | "changed" | "added" | "removed"
    public string StatusBadge { get; set; } = "=";
    public string StatusColorHex { get; set; } = "#64748B";
    public string RowBgHex { get; set; } = "Transparent";
    public string KeyText { get; set; } = string.Empty;
    public string LeftRowNo { get; set; } = string.Empty;
    public string RightRowNo { get; set; } = string.Empty;
    public string DiffColumnsSummary { get; set; } = string.Empty;
    public string LeftPreview { get; set; } = string.Empty;
    public string RightPreview { get; set; } = string.Empty;
    public List<CellDiffDetail> CellDiffs { get; set; } = new();
    public bool IsDiff => Kind != "same";
}

public class TableDiffResult
{
    public List<string> SheetNames { get; set; } = new();
    public string ActiveSheet { get; set; } = string.Empty;
    public List<string> Headers { get; set; } = new();
    public List<TableDiffRow> Rows { get; set; } = new();
    public int AddedCount { get; set; }
    public int RemovedCount { get; set; }
    public int ChangedCount { get; set; }
    public int SameCount { get; set; }
}

public static class TableDiffService
{
    static TableDiffService()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    public static bool IsTableFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".xlsx" or ".csv" or ".tsv";
    }

    public static List<string> GetSheetNames(string path)
    {
        if (!File.Exists(path)) return new List<string>();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".xlsx") return new List<string> { Path.GetFileName(path) };

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            return ReadWorkbookSheetMap(zip).Select(x => x.Name).ToList();
        }
        catch
        {
            return new List<string> { "Sheet1" };
        }
    }

    public static TableDiffResult CompareTables(
        string leftPath,
        string rightPath,
        string? sheetName = null,
        bool alignByFirstColumnKey = true,
        bool ignoreWhitespace = false,
        bool ignoreCase = false)
    {
        var leftSheets = GetSheetNames(leftPath);
        var rightSheets = GetSheetNames(rightPath);
        var allSheets = leftSheets.Union(rightSheets, StringComparer.OrdinalIgnoreCase).ToList();
        if (allSheets.Count == 0) allSheets.Add("Sheet1");

        string targetSheet = !string.IsNullOrEmpty(sheetName) && allSheets.Contains(sheetName, StringComparer.OrdinalIgnoreCase)
            ? sheetName
            : allSheets[0];

        var leftData = LoadTableSheet(leftPath, targetSheet);
        var rightData = LoadTableSheet(rightPath, targetSheet);

        int colCount = Math.Max(leftData.Headers.Count, rightData.Headers.Count);
        var headers = new List<string>(colCount);
        for (int c = 0; c < colCount; c++)
        {
            string lh = c < leftData.Headers.Count ? leftData.Headers[c] : string.Empty;
            string rh = c < rightData.Headers.Count ? rightData.Headers[c] : string.Empty;
            headers.Add(!string.IsNullOrWhiteSpace(lh) ? lh : (!string.IsNullOrWhiteSpace(rh) ? rh : $"Col{c + 1}"));
        }

        var result = new TableDiffResult
        {
            SheetNames = allSheets,
            ActiveSheet = targetSheet,
            Headers = headers
        };

        if (alignByFirstColumnKey && colCount > 0)
            CompareByKeyColumn(leftData, rightData, headers, ignoreWhitespace, ignoreCase, result);
        else
            CompareByRowIndex(leftData, rightData, headers, ignoreWhitespace, ignoreCase, result);

        return result;
    }

    private static void CompareByKeyColumn(
        TableSheetData left,
        TableSheetData right,
        List<string> headers,
        bool ignoreWs,
        bool ignoreCase,
        TableDiffResult result)
    {
        var cmp = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var leftMap = new Dictionary<string, (int RowNo, string[] Cells)>(cmp);
        var leftOrder = new List<string>();
        var leftDupCount = new Dictionary<string, int>(cmp);

        for (int i = 0; i < left.Rows.Count; i++)
        {
            string rawKey = left.Rows[i].Length > 0 ? left.Rows[i][0].Trim() : string.Empty;
            string key = string.IsNullOrEmpty(rawKey) ? $"#Row{i + 2}" : rawKey;
            if (leftMap.ContainsKey(key))
            {
                int n = leftDupCount.TryGetValue(key, out int c) ? c + 1 : 2;
                leftDupCount[key] = n;
                key = $"{key} ({n})";
            }
            leftMap[key] = (i + 2, left.Rows[i]);
            leftOrder.Add(key);
        }

        var rightMap = new Dictionary<string, (int RowNo, string[] Cells)>(cmp);
        var rightOrder = new List<string>();
        var rightDupCount = new Dictionary<string, int>(cmp);

        for (int i = 0; i < right.Rows.Count; i++)
        {
            string rawKey = right.Rows[i].Length > 0 ? right.Rows[i][0].Trim() : string.Empty;
            string key = string.IsNullOrEmpty(rawKey) ? $"#Row{i + 2}" : rawKey;
            if (rightMap.ContainsKey(key))
            {
                int n = rightDupCount.TryGetValue(key, out int c) ? c + 1 : 2;
                rightDupCount[key] = n;
                key = $"{key} ({n})";
            }
            rightMap[key] = (i + 2, right.Rows[i]);
            rightOrder.Add(key);
        }

        var seen = new HashSet<string>(cmp);
        foreach (string key in leftOrder)
        {
            seen.Add(key);
            var lEntry = leftMap[key];
            if (rightMap.TryGetValue(key, out var rEntry))
                result.Rows.Add(BuildComparedRow(key, lEntry.RowNo, lEntry.Cells, rEntry.RowNo, rEntry.Cells, headers, ignoreWs, ignoreCase, result));
            else
                result.Rows.Add(BuildRemovedRow(key, lEntry.RowNo, lEntry.Cells, headers, result));
        }

        foreach (string key in rightOrder)
        {
            if (seen.Contains(key)) continue;
            var rEntry = rightMap[key];
            result.Rows.Add(BuildAddedRow(key, rEntry.RowNo, rEntry.Cells, headers, result));
        }
    }

    private static void CompareByRowIndex(
        TableSheetData left,
        TableSheetData right,
        List<string> headers,
        bool ignoreWs,
        bool ignoreCase,
        TableDiffResult result)
    {
        int maxRows = Math.Max(left.Rows.Count, right.Rows.Count);
        for (int i = 0; i < maxRows; i++)
        {
            bool hasL = i < left.Rows.Count;
            bool hasR = i < right.Rows.Count;
            string key = hasL && left.Rows[i].Length > 0 && !string.IsNullOrWhiteSpace(left.Rows[i][0])
                ? left.Rows[i][0]
                : (hasR && right.Rows[i].Length > 0 && !string.IsNullOrWhiteSpace(right.Rows[i][0]) ? right.Rows[i][0] : $"Row {i + 2}");

            if (hasL && hasR)
                result.Rows.Add(BuildComparedRow(key, i + 2, left.Rows[i], i + 2, right.Rows[i], headers, ignoreWs, ignoreCase, result));
            else if (hasL)
                result.Rows.Add(BuildRemovedRow(key, i + 2, left.Rows[i], headers, result));
            else
                result.Rows.Add(BuildAddedRow(key, i + 2, right.Rows[i], headers, result));
        }
    }

    private static TableDiffRow BuildComparedRow(
        string key, int lRow, string[] lCells, int rRow, string[] rCells,
        List<string> headers, bool ignoreWs, bool ignoreCase, TableDiffResult result)
    {
        var diffs = new List<CellDiffDetail>();
        int cols = Math.Max(headers.Count, Math.Max(lCells.Length, rCells.Length));
        for (int c = 0; c < cols; c++)
        {
            string lv = c < lCells.Length ? lCells[c] : string.Empty;
            string rv = c < rCells.Length ? rCells[c] : string.Empty;
            if (!CellsEqual(lv, rv, ignoreWs, ignoreCase))
            {
                string colName = c < headers.Count ? headers[c] : $"Col{c + 1}";
                diffs.Add(new CellDiffDetail { ColumnName = colName, LeftValue = lv, RightValue = rv, Status = "≠ 修改" });
            }
        }

        if (diffs.Count == 0)
        {
            result.SameCount++;
            return new TableDiffRow
            {
                Kind = "same", StatusBadge = "=", StatusColorHex = "#64748B", RowBgHex = "Transparent",
                KeyText = key, LeftRowNo = lRow.ToString(), RightRowNo = rRow.ToString(),
                DiffColumnsSummary = "完全一致",
                LeftPreview = FormatRowPreview(lCells), RightPreview = FormatRowPreview(rCells)
            };
        }

        result.ChangedCount++;
        return new TableDiffRow
        {
            Kind = "changed", StatusBadge = "≠ 修改", StatusColorHex = "#F59E0B", RowBgHex = "#2EEAB308",
            KeyText = key, LeftRowNo = lRow.ToString(), RightRowNo = rRow.ToString(),
            DiffColumnsSummary = $"{diffs.Count} 列不同：{string.Join(", ", diffs.Take(6).Select(d => d.ColumnName))}{(diffs.Count > 6 ? "..." : "")}",
            LeftPreview = string.Join(" | ", diffs.Take(5).Select(d => $"{d.ColumnName}={Trunc(d.LeftValue)}")),
            RightPreview = string.Join(" | ", diffs.Take(5).Select(d => $"{d.ColumnName}={Trunc(d.RightValue)}")),
            CellDiffs = diffs
        };
    }

    private static TableDiffRow BuildRemovedRow(string key, int lRow, string[] lCells, List<string> headers, TableDiffResult result)
    {
        result.RemovedCount++;
        var diffs = new List<CellDiffDetail>();
        for (int c = 0; c < lCells.Length; c++)
        {
            if (string.IsNullOrEmpty(lCells[c])) continue;
            diffs.Add(new CellDiffDetail { ColumnName = c < headers.Count ? headers[c] : $"Col{c + 1}", LeftValue = lCells[c], RightValue = "", Status = "- 仅左侧" });
        }
        return new TableDiffRow
        {
            Kind = "removed", StatusBadge = "- 仅左侧", StatusColorHex = "#F43F5E", RowBgHex = "#30EF4444",
            KeyText = key, LeftRowNo = lRow.ToString(), RightRowNo = "",
            DiffColumnsSummary = "右侧缺失该行",
            LeftPreview = FormatRowPreview(lCells), RightPreview = "",
            CellDiffs = diffs
        };
    }

    private static TableDiffRow BuildAddedRow(string key, int rRow, string[] rCells, List<string> headers, TableDiffResult result)
    {
        result.AddedCount++;
        var diffs = new List<CellDiffDetail>();
        for (int c = 0; c < rCells.Length; c++)
        {
            if (string.IsNullOrEmpty(rCells[c])) continue;
            diffs.Add(new CellDiffDetail { ColumnName = c < headers.Count ? headers[c] : $"Col{c + 1}", LeftValue = "", RightValue = rCells[c], Status = "+ 仅右侧" });
        }
        return new TableDiffRow
        {
            Kind = "added", StatusBadge = "+ 仅右侧", StatusColorHex = "#10B981", RowBgHex = "#3010B981",
            KeyText = key, LeftRowNo = "", RightRowNo = rRow.ToString(),
            DiffColumnsSummary = "右侧新增该行",
            LeftPreview = "", RightPreview = FormatRowPreview(rCells),
            CellDiffs = diffs
        };
    }

    private static bool CellsEqual(string a, string b, bool ignoreWs, bool ignoreCase)
    {
        if (ignoreWs) { a = a.Trim(); b = b.Trim(); }
        return string.Equals(a, b, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static string FormatRowPreview(string[] cells)
        => string.Join(" | ", cells.Skip(1).Take(6).Select(Trunc));

    private static string Trunc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "∅";
        string clean = s.Replace("\r", "").Replace("\n", "↵");
        return clean.Length > 140 ? clean[..140] + "…" : clean;
    }

    public static void ExportTableDiffCsv(TableDiffResult diff, string outputCsvPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("状态,主键/行,左行号,右行号,差异列名,左侧值,右侧值");
        string Esc(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        foreach (var row in diff.Rows.Where(r => r.IsDiff))
        {
            if (row.CellDiffs.Count == 0)
            {
                sb.AppendLine($"{Esc(row.StatusBadge)},{Esc(row.KeyText)},{row.LeftRowNo},{row.RightRowNo},{Esc(row.DiffColumnsSummary)},{Esc(row.LeftPreview)},{Esc(row.RightPreview)}");
            }
            else
            {
                foreach (var c in row.CellDiffs)
                    sb.AppendLine($"{Esc(row.StatusBadge)},{Esc(row.KeyText)},{row.LeftRowNo},{row.RightRowNo},{Esc(c.ColumnName)},{Esc(c.LeftValue)},{Esc(c.RightValue)}");
            }
        }
        File.WriteAllText(outputCsvPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void ExportTableDiffHtml(string leftPath, string rightPath, TableDiffResult diff, string outputHtmlPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'><title>顺压 FlowZip 表格对比报告</title>");
        sb.AppendLine("<style>body{background:#0b101d;color:#e2e8f0;font-family:'Microsoft YaHei UI',Consolas,sans-serif;margin:20px;font-size:13px}");
        sb.AppendLine("h2{color:#38bdf8;margin:0 0 8px}table{width:100%;border-collapse:collapse}th,td{border:1px solid #1e293b;padding:6px 9px;vertical-align:top}");
        sb.AppendLine("th{background:#162033;color:#93c5fd;text-align:left}.chg{background:#33260b}.add{background:#0d3326}.rem{background:#3b1320}</style></head><body>");
        sb.AppendLine($"<h2>📊 顺压 FlowZip 表格对比报告 ({WebUtility.HtmlEncode(diff.ActiveSheet)})</h2>");
        sb.AppendLine($"<p>左侧：{WebUtility.HtmlEncode(leftPath)}<br>右侧：{WebUtility.HtmlEncode(rightPath)}<br>统计：修改 ≠{diff.ChangedCount} · 新增 +{diff.AddedCount} · 删除 -{diff.RemovedCount} · 一致 {diff.SameCount}</p>");
        sb.AppendLine("<table><tr><th>状态</th><th>主键</th><th>左行</th><th>右行</th><th>差异列</th><th>左侧值</th><th>右侧值</th></tr>");
        foreach (var row in diff.Rows.Where(r => r.IsDiff))
        {
            string cls = row.Kind == "added" ? "add" : row.Kind == "removed" ? "rem" : "chg";
            if (row.CellDiffs.Count == 0)
            {
                sb.AppendLine($"<tr class='{cls}'><td>{WebUtility.HtmlEncode(row.StatusBadge)}</td><td>{WebUtility.HtmlEncode(row.KeyText)}</td><td>{row.LeftRowNo}</td><td>{row.RightRowNo}</td><td>{WebUtility.HtmlEncode(row.DiffColumnsSummary)}</td><td>{WebUtility.HtmlEncode(row.LeftPreview)}</td><td>{WebUtility.HtmlEncode(row.RightPreview)}</td></tr>");
            }
            else
            {
                foreach (var c in row.CellDiffs)
                    sb.AppendLine($"<tr class='{cls}'><td>{WebUtility.HtmlEncode(row.StatusBadge)}</td><td>{WebUtility.HtmlEncode(row.KeyText)}</td><td>{row.LeftRowNo}</td><td>{row.RightRowNo}</td><td><b>{WebUtility.HtmlEncode(c.ColumnName)}</b></td><td>{WebUtility.HtmlEncode(c.LeftValue)}</td><td>{WebUtility.HtmlEncode(c.RightValue)}</td></tr>");
            }
        }
        sb.AppendLine("</table></body></html>");
        File.WriteAllText(outputHtmlPath, sb.ToString(), new UTF8Encoding(false));
    }

    // ==================== Native Zero-Dependency XLSX & CSV/TSV Reader ====================
    public static TableSheetData LoadTableSheet(string path, string sheetName)
    {
        if (!File.Exists(path)) return new TableSheetData { SheetName = sheetName };
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".xlsx") return ParseXlsxSheet(path, sheetName);
        return ParseDelimited(path, ext == ".tsv" ? '\t' : ',');
    }

    private static List<(string Name, string EntryPath)> ReadWorkbookSheetMap(ZipArchive zip)
    {
        var result = new List<(string Name, string EntryPath)>();
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wbEntry == null) return result;

        var relMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (relEntry != null)
        {
            using var rs = relEntry.Open();
            var rdoc = XDocument.Load(rs);
            foreach (var rel in rdoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = rel.Attribute("Id")?.Value;
                string? target = rel.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    string norm = target.TrimStart('/');
                    if (!norm.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) norm = "xl/" + norm;
                    relMap[id] = norm;
                }
            }
        }

        using var ws = wbEntry.Open();
        var wdoc = XDocument.Load(ws);
        int idx = 1;
        foreach (var sh in wdoc.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            string name = sh.Attribute("name")?.Value ?? $"Sheet{idx}";
            string? rid = sh.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
            string entryPath = (!string.IsNullOrEmpty(rid) && relMap.TryGetValue(rid, out string? mapped))
                ? mapped
                : $"xl/worksheets/sheet{idx}.xml";
            result.Add((name, entryPath));
            idx++;
        }
        return result;
    }

    private static TableSheetData ParseXlsxSheet(string path, string sheetName)
    {
        var data = new TableSheetData { SheetName = sheetName };
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);

        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry != null)
        {
            using var s = ssEntry.Open();
            var doc = XDocument.Load(s);
            foreach (var si in doc.Descendants().Where(e => e.Name.LocalName == "si"))
                sharedStrings.Add(string.Concat(si.Descendants().Where(t => t.Name.LocalName == "t").Select(t => t.Value)));
        }

        var map = ReadWorkbookSheetMap(zip);
        string? sheetPath = map.FirstOrDefault(x => string.Equals(x.Name, sheetName, StringComparison.OrdinalIgnoreCase)).EntryPath
                            ?? map.FirstOrDefault().EntryPath
                            ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase))?.FullName;
        if (string.IsNullOrEmpty(sheetPath)) return data;

        var sheetEntry = zip.GetEntry(sheetPath);
        if (sheetEntry == null) return data;

        using var shStream = sheetEntry.Open();
        var shDoc = XDocument.Load(shStream);
        var rawRows = new List<Dictionary<int, string>>();
        int maxCol = 0;

        foreach (var rowEl in shDoc.Descendants().Where(e => e.Name.LocalName == "row"))
        {
            var dict = new Dictionary<int, string>();
            int fallbackCol = 0;
            foreach (var cEl in rowEl.Elements().Where(e => e.Name.LocalName == "c"))
            {
                string? cellRef = cEl.Attribute("r")?.Value;
                int colIdx = !string.IsNullOrEmpty(cellRef) ? ParseColumnIndex(cellRef) : fallbackCol;
                fallbackCol = colIdx + 1;
                if (colIdx + 1 > maxCol) maxCol = colIdx + 1;

                string type = cEl.Attribute("t")?.Value ?? string.Empty;
                string val = string.Empty;
                if (type == "s")
                {
                    string? vStr = cEl.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
                    if (int.TryParse(vStr, out int sIdx) && sIdx >= 0 && sIdx < sharedStrings.Count)
                        val = sharedStrings[sIdx];
                }
                else if (type == "inlineStr")
                {
                    val = string.Concat(cEl.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
                }
                else
                {
                    val = cEl.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? string.Empty;
                }
                dict[colIdx] = val;
            }
            if (dict.Count > 0) rawRows.Add(dict);
        }

        if (rawRows.Count == 0) return data;

        // Smart Header Detection: if Row 1 is mostly duplicate type tags (e.g. STRING/INT in game config tables),
        // enrich with Row 2/3 real field names + Excel column letters (A, B, C...) so columns are clearly distinguishable!
        var first = rawRows[0];
        var rawH1 = new List<string>(maxCol);
        for (int c = 0; c < maxCol; c++)
            rawH1.Add(first.TryGetValue(c, out string? h) ? h.Trim() : string.Empty);

        bool looksLikeTypeRow = rawH1.Count >= 3 &&
            rawH1.Count(h => h.Equals("STRING", StringComparison.OrdinalIgnoreCase) ||
                             h.Equals("INT", StringComparison.OrdinalIgnoreCase) ||
                             h.Equals("FLOAT", StringComparison.OrdinalIgnoreCase) ||
                             h.Equals("BOOL", StringComparison.OrdinalIgnoreCase)) >= rawH1.Count / 2;

        var labelRow = (looksLikeTypeRow && rawRows.Count >= 2) ? rawRows[1] : first;
        for (int c = 0; c < maxCol; c++)
        {
            string colLetter = ToExcelColumnLetter(c);
            string name = labelRow.TryGetValue(c, out string? h) && !string.IsNullOrWhiteSpace(h) ? h.Trim() : $"Col{c + 1}";
            data.Headers.Add(looksLikeTypeRow ? $"{colLetter}:{name}" : name);
        }

        // Remaining rows
        for (int r = 1; r < rawRows.Count; r++)
        {
            var dict = rawRows[r];
            var arr = new string[maxCol];
            for (int c = 0; c < maxCol; c++)
                arr[c] = dict.TryGetValue(c, out string? v) ? v : string.Empty;
            data.Rows.Add(arr);
        }
        return data;
    }

    private static string ToExcelColumnLetter(int index)
    {
        var sb = new StringBuilder();
        int n = index + 1;
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }
        return sb.ToString();
    }

    private static int ParseColumnIndex(string cellRef)
    {
        int col = 0;
        foreach (char ch in cellRef)
        {
            if (ch >= 'A' && ch <= 'Z') col = col * 26 + (ch - 'A' + 1);
            else if (ch >= 'a' && ch <= 'z') col = col * 26 + (ch - 'a' + 1);
            else break;
        }
        return Math.Max(0, col - 1);
    }

    private static TableSheetData ParseDelimited(string path, char sep)
    {
        var data = new TableSheetData { SheetName = Path.GetFileName(path) };
        byte[] bytes = File.ReadAllBytes(path);
        string text;
        try
        {
            var utf8Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
            text = utf8Strict.GetString(bytes).TrimStart('\uFEFF');
        }
        catch
        {
            text = Encoding.GetEncoding(936).GetString(bytes);
        }

        using var sr = new StringReader(text);
        string? header = sr.ReadLine();
        if (header == null) return data;
        var hList = SplitDelimitedLine(header, sep);
        data.Headers.AddRange(hList.Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Col{i + 1}" : h.Trim()));

        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            if (string.IsNullOrEmpty(line)) continue;
            data.Rows.Add(SplitDelimitedLine(line, sep).ToArray());
        }
        return data;
    }

    private static List<string> SplitDelimitedLine(string line, char sep)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == sep && !inQuotes)
            {
                res.Add(sb.ToString());
                sb.Clear();
            }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }
}
