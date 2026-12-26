using System.Data;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Controls;
using System.Xml.Linq;

namespace FlowZip.Views;

public partial class DataTableViewerView : UserControl, IDisposable
{
    private DataTable _table = new();
    private CancellationTokenSource? _filterCts;

    public void Dispose()
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;
    }

    public DataTableViewerView(string filePath)
    {
        InitializeComponent();
        TitleText.Text = $"📊 {Path.GetFileName(filePath)}";
        LoadTableAsync(filePath);
    }

    private async void LoadTableAsync(string filePath)
    {
        StatusText.Text = "正在解析表格数据...";
        try
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            _table = await Task.Run(() => ext == ".xlsx" ? ParseXlsx(filePath) : ParseDelimited(filePath, ext == ".tsv" ? '\t' : ','));
            GridTable.ItemsSource = _table.DefaultView;
            MetaText.Text = $"{_table.Rows.Count} 行 × {_table.Columns.Count} 列";
            StatusText.Text = $"免装 Office 极速预览 · {filePath}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"解析失败：{ex.Message}";
        }
    }

    private async void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        var cts = new CancellationTokenSource();
        _filterCts = cts;

        try
        {
            await Task.Delay(150, cts.Token);
            if (cts.IsCancellationRequested) return;
        }
        catch (OperationCanceledException) { return; }

        string q = FilterBox.Text.Trim().Replace("'", "''");
        if (string.IsNullOrEmpty(q))
        {
            _table.DefaultView.RowFilter = string.Empty;
            return;
        }
        var clauses = _table.Columns.Cast<DataColumn>()
            .Select(c => $"CONVERT([{c.ColumnName}], System.String) LIKE '%{q}%'");
        try { _table.DefaultView.RowFilter = string.Join(" OR ", clauses); } catch { }
    }

    private static DataTable ParseDelimited(string path, char sep)
    {
        var dt = new DataTable();
        using var reader = new StreamReader(path, Encoding.UTF8, true);
        string? headerLine = reader.ReadLine();
        if (headerLine == null) return dt;

        var headers = SplitLine(headerLine, sep);
        for (int i = 0; i < headers.Count; i++)
        {
            string colName = string.IsNullOrWhiteSpace(headers[i]) ? $"Col{i + 1}" : headers[i].Trim();
            while (dt.Columns.Contains(colName)) colName += "_";
            dt.Columns.Add(colName);
        }

        int rowLimit = 5000;
        while (!reader.EndOfStream && dt.Rows.Count < rowLimit)
        {
            string? line = reader.ReadLine();
            if (line == null) break;
            var cells = SplitLine(line, sep);
            var row = dt.NewRow();
            for (int i = 0; i < dt.Columns.Count; i++)
                row[i] = i < cells.Count ? cells[i] : string.Empty;
            dt.Rows.Add(row);
        }
        return dt;
    }

    private static List<string> SplitLine(string line, char sep)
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

    private static DataTable ParseXlsx(string path)
    {
        var dt = new DataTable();
        using var zip = ZipFile.OpenRead(path);
        var sharedStrings = new List<string>();

        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry != null)
        {
            using var s = ssEntry.Open();
            var doc = XDocument.Load(s);
            XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var si in doc.Descendants(ns + "si"))
                sharedStrings.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));
        }

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase));
        if (sheetEntry == null) return dt;

        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        XNamespace sns = sheetDoc.Root?.Name.Namespace ?? XNamespace.None;

        var rowsData = new List<List<string>>();
        int maxCols = 0;
        foreach (var rowEl in sheetDoc.Descendants(sns + "row").Take(2000))
        {
            var rowCells = new List<string>();
            foreach (var c in rowEl.Elements(sns + "c"))
            {
                string? type = c.Attribute("t")?.Value;
                string val = c.Element(sns + "v")?.Value ?? string.Concat(c.Descendants(sns + "t").Select(t => t.Value));
                if (type == "s" && int.TryParse(val, out int idx) && idx >= 0 && idx < sharedStrings.Count)
                    val = sharedStrings[idx];
                rowCells.Add(val);
            }
            maxCols = Math.Max(maxCols, rowCells.Count);
            rowsData.Add(rowCells);
        }

        for (int i = 0; i < maxCols; i++)
        {
            string h = (rowsData.Count > 0 && i < rowsData[0].Count && !string.IsNullOrWhiteSpace(rowsData[0][i]))
                ? rowsData[0][i]
                : $"列 {i + 1}";
            while (dt.Columns.Contains(h)) h += "_";
            dt.Columns.Add(h);
        }

        foreach (var r in rowsData.Skip(1))
        {
            var dr = dt.NewRow();
            for (int i = 0; i < maxCols; i++)
                dr[i] = i < r.Count ? r[i] : string.Empty;
            dt.Rows.Add(dr);
        }
        return dt;
    }
}
