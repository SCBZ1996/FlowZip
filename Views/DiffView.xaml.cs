using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class DiffView : UserControl
{
    // Table Diff state
    private TableDiffResult? _lastTableDiff;
    private List<TableDiffRow> _visibleTableRows = new();
    private List<int> _tableDiffIndices = new();
    private int _tableDiffCursor = -1;
    private bool _suppressSheetChange;

    // Text Diff state
    private List<SideBySideDiffRow> _allTextRows = new();
    private List<SideBySideDiffRow> _visibleTextRows = new();
    private List<int> _diffRowIndices = new();
    private int _currentDiffCursor = -1;

    // Folder & Hex state
    private List<FolderDiffItem> _allFolderItems = new();
    private List<HexDiffRow> _allHexRows = new();
    private List<HexDiffRow> _visibleHexRows = new();
    private List<int> _hexDiffIndices = new();
    private int _hexDiffCursor = -1;
    private bool _suppressHistorySelect;

    public DiffView()
    {
        InitializeComponent();
        RefreshDiffHistoryCombo();
    }

    private void RefreshDiffHistoryCombo()
    {
        _suppressHistorySelect = true;
        try
        {
            DiffHistoryCombo.ItemsSource = null;
            DiffHistoryCombo.ItemsSource = SettingsService.Current.RecentDiffSessions.ToList();
            DiffHistoryCombo.SelectedIndex = -1;
        }
        finally { _suppressHistorySelect = false; }
    }

    private void OnDiffHistorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressHistorySelect || DiffHistoryCombo.SelectedItem is not DiffHistoryItem item) return;
        switch (item.Mode)
        {
            case "table":
                if (!File.Exists(item.LeftPath) || !File.Exists(item.RightPath)) { TableDiffStatus.Text = "⚠️ 该历史记录中的表格文件已不存在。"; return; }
                TableLeftBox.Text = item.LeftPath; TableRightBox.Text = item.RightPath;
                DiffTabs.SelectedIndex = 0;
                OnRunTableDiffClick(sender, e);
                break;
            case "folder":
                if (!Directory.Exists(item.LeftPath) || !Directory.Exists(item.RightPath)) { FolderDiffStatus.Text = "⚠️ 该历史记录中的目录已不存在。"; return; }
                LeftDirBox.Text = item.LeftPath; RightDirBox.Text = item.RightPath;
                DiffTabs.SelectedIndex = 2;
                OnRunFolderDiffClick(sender, e);
                break;
            case "hex":
                if (!File.Exists(item.LeftPath) || !File.Exists(item.RightPath)) { HexDiffStatus.Text = "⚠️ 该历史记录中的文件已不存在。"; return; }
                HexLeftBox.Text = item.LeftPath; HexRightBox.Text = item.RightPath;
                DiffTabs.SelectedIndex = 3;
                OnRunHexDiffClick(sender, e);
                break;
            default:
                if (!File.Exists(item.LeftPath) || !File.Exists(item.RightPath)) { TextDiffStatus.Text = "⚠️ 该历史记录中的文件已不存在。"; return; }
                LeftFileBox.Text = item.LeftPath; RightFileBox.Text = item.RightPath;
                DiffTabs.SelectedIndex = 1;
                OnRunTextDiffClick(sender, e);
                break;
        }
    }

    private void OnClearDiffHistoryClick(object sender, RoutedEventArgs e)
    {
        SettingsService.ClearDiffHistory();
        RefreshDiffHistoryCombo();
    }

    private static bool IsBinaryFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".bytes" or ".dll" or ".exe" or ".bin" or ".dat" or ".so" or ".o" or ".pdb" or ".zip" or ".7z" or ".rar" or ".png" or ".jpg" or ".webp" or ".mp4" or ".pdf")
            return true;
        return false;
    }

    private void OnDiffDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private static string[]? ExtractDroppedPaths(System.Windows.DragEventArgs e)
        => e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[]
            : null;

    // ==================== Smart Unified Drag & Drop Routing ====================
    private void OnDiffDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;

        var dirs = paths.Where(Directory.Exists).ToList();
        var files = paths.Where(File.Exists).ToList();

        if (dirs.Count > 0 && files.Count == 0)
        {
            DiffTabs.SelectedIndex = 2; // Folder Compare
            if (dirs.Count >= 2)
            {
                LeftDirBox.Text = dirs[0]; RightDirBox.Text = dirs[1];
                OnRunFolderDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(LeftDirBox.Text) || !Directory.Exists(LeftDirBox.Text.Trim()))
            {
                LeftDirBox.Text = dirs[0];
                FolderDiffStatus.Text = $"已放入左侧目录：{dirs[0]}，再拖入第二个目录即自动对比。";
            }
            else { RightDirBox.Text = dirs[0]; OnRunFolderDiffClick(sender, e); }
            return;
        }

        if (files.Count == 0) return;

        // Auto-route .xlsx/.csv/.tsv -> Table Compare!
        if (files.Any(TableDiffService.IsTableFile))
        {
            DiffTabs.SelectedIndex = 0;
            if (files.Count >= 2)
            {
                TableLeftBox.Text = files[0]; TableRightBox.Text = files[1];
                OnRunTableDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(TableLeftBox.Text) || !File.Exists(TableLeftBox.Text.Trim()))
            {
                TableLeftBox.Text = files[0];
                TableDiffStatus.Text = $"已放入左侧表格：{Path.GetFileName(files[0])}，再拖入右侧表格即自动比对。";
            }
            else { TableRightBox.Text = files[0]; OnRunTableDiffClick(sender, e); }
            return;
        }

        // Auto-route binary / .bytes -> Hex Compare!
        if (files.Any(IsBinaryFile) || DiffTabs.SelectedIndex == 3)
        {
            DiffTabs.SelectedIndex = 3;
            if (files.Count >= 2)
            {
                HexLeftBox.Text = files[0]; HexRightBox.Text = files[1];
                OnRunHexDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(HexLeftBox.Text) || !File.Exists(HexLeftBox.Text.Trim()))
            {
                HexLeftBox.Text = files[0];
                HexDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(files[0])}，再拖入右侧文件即自动比对。";
            }
            else { HexRightBox.Text = files[0]; OnRunHexDiffClick(sender, e); }
            return;
        }

        // Default: Side-by-Side Text / Code Compare
        DiffTabs.SelectedIndex = 1;
        if (files.Count >= 2)
        {
            LeftFileBox.Text = files[0]; RightFileBox.Text = files[1];
            OnRunTextDiffClick(sender, e);
        }
        else if (string.IsNullOrWhiteSpace(LeftFileBox.Text) || !File.Exists(LeftFileBox.Text.Trim()))
        {
            LeftFileBox.Text = files[0];
            TextDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(files[0])}，再拖入第二个文件即自动对比。";
        }
        else { RightFileBox.Text = files[0]; OnRunTextDiffClick(sender, e); }
    }

    // ==================== 0. Table / Excel Compare ====================
    private void OnTableLeftDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        TableLeftBox.Text = paths[0];
        if (paths.Length >= 2 && File.Exists(paths[1])) TableRightBox.Text = paths[1];
        if (File.Exists(TableRightBox.Text.Trim())) OnRunTableDiffClick(sender, e);
    }

    private void OnTableRightDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        TableRightBox.Text = paths[0];
        if (File.Exists(TableLeftBox.Text.Trim())) OnRunTableDiffClick(sender, e);
    }

    private void OnPickTableLeftClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择左侧表格", Filter = "表格文件 (*.xlsx;*.csv;*.tsv)|*.xlsx;*.csv;*.tsv|所有文件 (*.*)|*.*" };
        if (dlg.ShowDialog() == true) TableLeftBox.Text = dlg.FileName;
    }

    private void OnPickTableRightClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择右侧表格", Filter = "表格文件 (*.xlsx;*.csv;*.tsv)|*.xlsx;*.csv;*.tsv|所有文件 (*.*)|*.*" };
        if (dlg.ShowDialog() == true) TableRightBox.Text = dlg.FileName;
    }

    private void OnSwapTableFilesClick(object sender, RoutedEventArgs e)
    {
        (TableLeftBox.Text, TableRightBox.Text) = (TableRightBox.Text, TableLeftBox.Text);
        if (File.Exists(TableLeftBox.Text.Trim()) && File.Exists(TableRightBox.Text.Trim()))
            OnRunTableDiffClick(sender, e);
    }

    private void OnTableSheetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressSheetChange && IsLoaded && File.Exists(TableLeftBox.Text.Trim()) && File.Exists(TableRightBox.Text.Trim()))
            OnRunTableDiffClick(sender, e);
    }

    private void OnTableOptionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && File.Exists(TableLeftBox.Text.Trim()) && File.Exists(TableRightBox.Text.Trim()))
            OnRunTableDiffClick(sender, e);
    }

    private async void OnRunTableDiffClick(object sender, RoutedEventArgs e)
    {
        string l = TableLeftBox.Text.Trim();
        string r = TableRightBox.Text.Trim();
        if (!File.Exists(l) || !File.Exists(r))
        {
            System.Windows.MessageBox.Show("请先选择或拖入两个有效的 .xlsx / .csv / .tsv 表格文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string? selectedSheet = TableSheetCombo.SelectedItem as string;
        bool alignKey = ((TableAlignCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "key") == "key";
        bool ignoreWs = TableIgnoreWsCheck.IsChecked == true;
        bool ignoreCase = TableIgnoreCaseCheck.IsChecked == true;

        TableDiffStatus.Text = "正在免 Office 解析工作簿并按主键比对单元格差异...";
        try
        {
            var diff = await Task.Run(() => TableDiffService.CompareTables(l, r, selectedSheet, alignKey, ignoreWs, ignoreCase));
            _lastTableDiff = diff;

            _suppressSheetChange = true;
            TableSheetCombo.ItemsSource = diff.SheetNames;
            TableSheetCombo.SelectedItem = diff.ActiveSheet;
            _suppressSheetChange = false;

            ApplyTableFilter();
            SettingsService.AddDiffHistory("table", l, r);
            RefreshDiffHistoryCombo();
            TableDiffStatus.Text = $"[{diff.ActiveSheet}] 比对完成（{diff.Headers.Count} 列）：修改 ≠{diff.ChangedCount} 行 · 新增 +{diff.AddedCount} 行 · 删除 -{diff.RemovedCount} 行 · 一致 {diff.SameCount} 行";
        }
        catch (Exception ex)
        {
            TableDiffStatus.Text = $"表格比对失败：{ex.Message}";
        }
    }

    private void OnTableFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyTableFilter();
    }

    private void OnTableSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) ApplyTableFilter();
    }

    private void ApplyTableFilter()
    {
        if (_lastTableDiff == null) return;
        string mode = (TableFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "diff";
        string q = TableSearchBox.Text.Trim();

        IEnumerable<TableDiffRow> seq = mode switch
        {
            "diff" => _lastTableDiff.Rows.Where(r => r.IsDiff),
            "changed" => _lastTableDiff.Rows.Where(r => r.Kind == "changed"),
            "added" => _lastTableDiff.Rows.Where(r => r.Kind == "added"),
            "removed" => _lastTableDiff.Rows.Where(r => r.Kind == "removed"),
            "same" => _lastTableDiff.Rows.Where(r => !r.IsDiff),
            _ => _lastTableDiff.Rows
        };

        if (!string.IsNullOrEmpty(q))
        {
            seq = seq.Where(r =>
                r.KeyText.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.DiffColumnsSummary.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.LeftPreview.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.RightPreview.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        _visibleTableRows = seq.ToList();
        TableDiffList.ItemsSource = _visibleTableRows;
        _tableDiffIndices = _visibleTableRows
            .Select((r, i) => (r, i))
            .Where(x => x.r.IsDiff)
            .Select(x => x.i)
            .ToList();
        _tableDiffCursor = -1;
        TableNavText.Text = _tableDiffIndices.Count > 0 ? $"共 {_tableDiffIndices.Count} 条差异" : "无差异";
        CellDiffDetailList.ItemsSource = null;
    }

    private void OnNextTableDiffClick(object sender, RoutedEventArgs e) => JumpTableDiff(1);
    private void OnPrevTableDiffClick(object sender, RoutedEventArgs e) => JumpTableDiff(-1);

    private void JumpTableDiff(int delta)
    {
        if (_tableDiffIndices.Count == 0) return;
        _tableDiffCursor = _tableDiffCursor < 0
            ? (delta > 0 ? 0 : _tableDiffIndices.Count - 1)
            : (_tableDiffCursor + delta + _tableDiffIndices.Count) % _tableDiffIndices.Count;
        int idx = _tableDiffIndices[_tableDiffCursor];
        TableDiffList.SelectedIndex = idx;
        TableDiffList.ScrollIntoView(_visibleTableRows[idx]);
        TableNavText.Text = $"差异 {_tableDiffCursor + 1} / {_tableDiffIndices.Count}";
    }

    private void OnTableRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TableDiffList.SelectedItem is TableDiffRow row)
        {
            CellInspectorTitle.Text = $"🔎 主键「{row.KeyText}」逐列差异明细（共 {row.CellDiffs.Count} 列不同 · 左第 {row.LeftRowNo} 行 vs 右第 {row.RightRowNo} 行）";
            CellDiffDetailList.ItemsSource = row.CellDiffs;
        }
    }

    private void OnExportTableCsvClick(object sender, RoutedEventArgs e)
    {
        if (_lastTableDiff == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "导出表格差异 CSV", FileName = $"FlowZip_TableDiff_{_lastTableDiff.ActiveSheet}.csv", Filter = "CSV 表格 (*.csv)|*.csv" };
        if (dlg.ShowDialog() == true)
        {
            TableDiffService.ExportTableDiffCsv(_lastTableDiff, dlg.FileName);
            TableDiffStatus.Text = $"✅ 已导出差异 CSV：{dlg.FileName}";
        }
    }

    private void OnExportTableHtmlClick(object sender, RoutedEventArgs e)
    {
        if (_lastTableDiff == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "导出表格差异 HTML 报告", FileName = $"FlowZip_TableDiff_{_lastTableDiff.ActiveSheet}.html", Filter = "HTML 报告 (*.html)|*.html" };
        if (dlg.ShowDialog() == true)
        {
            TableDiffService.ExportTableDiffHtml(TableLeftBox.Text.Trim(), TableRightBox.Text.Trim(), _lastTableDiff, dlg.FileName);
            TableDiffStatus.Text = $"✅ 已导出表格 HTML 报告：{dlg.FileName}";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
    }

    // ==================== 1. Side-by-Side Text / Code Compare ====================
    private void OnLeftFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        if (TableDiffService.IsTableFile(paths[0])) { OnDiffDrop(sender, e); return; }
        LeftFileBox.Text = paths[0];
        if (paths.Length >= 2 && File.Exists(paths[1])) RightFileBox.Text = paths[1];
        if (File.Exists(RightFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
        else TextDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(paths[0])}，再拖入右侧文件即可自动对比。";
    }

    private void OnRightFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        if (TableDiffService.IsTableFile(paths[0])) { OnDiffDrop(sender, e); return; }
        RightFileBox.Text = paths[0];
        if (File.Exists(LeftFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
        else TextDiffStatus.Text = $"已放入右侧文件：{Path.GetFileName(paths[0])}，再拖入左侧文件即可自动对比。";
    }

    private void OnPickLeftFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择左侧基准文件" };
        if (dlg.ShowDialog() == true) LeftFileBox.Text = dlg.FileName;
    }

    private void OnPickRightFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择右侧对比文件" };
        if (dlg.ShowDialog() == true) RightFileBox.Text = dlg.FileName;
    }

    private void OnSwapTextFilesClick(object sender, RoutedEventArgs e)
    {
        (LeftFileBox.Text, RightFileBox.Text) = (RightFileBox.Text, LeftFileBox.Text);
        if (File.Exists(LeftFileBox.Text.Trim()) && File.Exists(RightFileBox.Text.Trim()))
            OnRunTextDiffClick(sender, e);
    }

    private void OnDiffOptionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && File.Exists(LeftFileBox.Text.Trim()) && File.Exists(RightFileBox.Text.Trim()))
            OnRunTextDiffClick(sender, e);
    }

    private async void OnRunTextDiffClick(object sender, RoutedEventArgs e)
    {
        string l = LeftFileBox.Text.Trim();
        string r = RightFileBox.Text.Trim();
        if (!File.Exists(l) || !File.Exists(r))
        {
            System.Windows.MessageBox.Show("请先选择或拖入两个有效文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Guard against binary table files being opened as raw text!
        if (TableDiffService.IsTableFile(l) || TableDiffService.IsTableFile(r))
        {
            TableLeftBox.Text = l;
            TableRightBox.Text = r;
            DiffTabs.SelectedIndex = 0;
            OnRunTableDiffClick(sender, e);
            return;
        }

        if (IsBinaryFile(l) || IsBinaryFile(r))
        {
            HexLeftBox.Text = l;
            HexRightBox.Text = r;
            DiffTabs.SelectedIndex = 3;
            OnRunHexDiffClick(sender, e);
            return;
        }

        bool ignoreWs = IgnoreWsCheck.IsChecked == true;
        bool ignoreCase = IgnoreCaseCheck.IsChecked == true;
        TextDiffStatus.Text = "正在计算双栏行级差异...";
        try
        {
            int added = 0, removed = 0, changed = 0;
            _allTextRows = await Task.Run(() => DiffService.DiffTextSideBySide(l, r, ignoreWs, ignoreCase, out added, out removed, out changed));
            ApplyTextFilter();
            SettingsService.AddDiffHistory("text", l, r);
            RefreshDiffHistoryCombo();
            TextDiffStatus.Text = $"对比完成：修改 ≠{changed} 处 · 新增 +{added} 行 · 删除 -{removed} 行 · 总计 {_allTextRows.Count} 行";
        }
        catch (Exception ex)
        {
            TextDiffStatus.Text = $"对比失败：{ex.Message}";
        }
    }

    private void OnTextFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyTextFilter();
    }

    private void ApplyTextFilter()
    {
        string mode = (TextFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        _visibleTextRows = mode switch
        {
            "diff" => _allTextRows.Where(r => r.IsDiff).ToList(),
            "same" => _allTextRows.Where(r => !r.IsDiff).ToList(),
            _ => _allTextRows
        };
        TextDiffList.ItemsSource = _visibleTextRows;
        _diffRowIndices = _visibleTextRows.Select((r, idx) => (r, idx)).Where(x => x.r.IsDiff).Select(x => x.idx).ToList();
        _currentDiffCursor = -1;
        DiffNavText.Text = _diffRowIndices.Count > 0 ? $"共 {_diffRowIndices.Count} 处差异" : "无差异";
    }

    private void OnNextDiffClick(object sender, RoutedEventArgs e) => JumpDiff(1);
    private void OnPrevDiffClick(object sender, RoutedEventArgs e) => JumpDiff(-1);

    private void JumpDiff(int delta)
    {
        if (_diffRowIndices.Count == 0) return;
        _currentDiffCursor = _currentDiffCursor < 0
            ? (delta > 0 ? 0 : _diffRowIndices.Count - 1)
            : (_currentDiffCursor + delta + _diffRowIndices.Count) % _diffRowIndices.Count;
        int rowIndex = _diffRowIndices[_currentDiffCursor];
        TextDiffList.SelectedIndex = rowIndex;
        TextDiffList.ScrollIntoView(_visibleTextRows[rowIndex]);
        DiffNavText.Text = $"差异 {_currentDiffCursor + 1} / {_diffRowIndices.Count}";
    }

    private void OnMergeLeftToRightClick(object sender, RoutedEventArgs e) => MergeSelectedLine(leftToRight: true);
    private void OnMergeRightToLeftClick(object sender, RoutedEventArgs e) => MergeSelectedLine(leftToRight: false);

    private void MergeSelectedLine(bool leftToRight)
    {
        if (TextDiffList.SelectedItem is not SideBySideDiffRow row || !row.IsDiff)
        {
            System.Windows.MessageBox.Show("请先选中一条差异行再执行合并。", "顺压对比", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string targetPath = leftToRight ? RightFileBox.Text.Trim() : LeftFileBox.Text.Trim();
        if (!File.Exists(targetPath)) return;

        try
        {
            var lines = File.ReadAllLines(targetPath).ToList();
            string targetLineNoStr = leftToRight ? row.RightLineNo : row.LeftLineNo;
            string sourceText = leftToRight ? row.LeftText : row.RightText;
            bool sourceHasLine = leftToRight ? !string.IsNullOrEmpty(row.LeftLineNo) : !string.IsNullOrEmpty(row.RightLineNo);

            if (int.TryParse(targetLineNoStr, out int lineNo) && lineNo >= 1 && lineNo <= lines.Count)
            {
                if (sourceHasLine) lines[lineNo - 1] = sourceText;
                else lines.RemoveAt(lineNo - 1);
            }
            else if (sourceHasLine) lines.Add(sourceText);

            File.WriteAllLines(targetPath, lines, new UTF8Encoding(false));
            OnRunTextDiffClick(this, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"合并写入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnExportHtmlReportClick(object sender, RoutedEventArgs e)
    {
        if (_allTextRows.Count == 0) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "导出 HTML 对比报告", FileName = "FlowZip_DiffReport.html", Filter = "HTML 报告 (*.html)|*.html" };
        if (dlg.ShowDialog() == true)
        {
            DiffService.ExportDiffHtmlReport(LeftFileBox.Text.Trim(), RightFileBox.Text.Trim(), _allTextRows, dlg.FileName);
            TextDiffStatus.Text = $"✅ 已导出对比报告：{dlg.FileName}";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
    }

    // ==================== 2. Folder Compare & Sync ====================
    private void OnLeftDirDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;
        string? dir = Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            LeftDirBox.Text = dir;
            if (paths.Length >= 2 && Directory.Exists(paths[1])) RightDirBox.Text = paths[1];
            if (Directory.Exists(RightDirBox.Text.Trim())) OnRunFolderDiffClick(sender, e);
        }
    }

    private void OnRightDirDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;
        string? dir = Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            RightDirBox.Text = dir;
            if (Directory.Exists(LeftDirBox.Text.Trim())) OnRunFolderDiffClick(sender, e);
        }
    }

    private void OnPickLeftDirClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择左侧目录", UseDescriptionForTitle = true };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) LeftDirBox.Text = dlg.SelectedPath;
    }

    private void OnPickRightDirClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择右侧目录", UseDescriptionForTitle = true };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) RightDirBox.Text = dlg.SelectedPath;
    }

    private async void OnRunFolderDiffClick(object sender, RoutedEventArgs e)
    {
        string l = LeftDirBox.Text.Trim();
        string r = RightDirBox.Text.Trim();
        if (!Directory.Exists(l) || !Directory.Exists(r))
        {
            System.Windows.MessageBox.Show("请先选择或拖入两个有效文件夹。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        FolderDiffStatus.Text = "正在比对双目录文件哈希...";
        try
        {
            _allFolderItems = await Task.Run(() => DiffService.DiffFolders(l, r));
            ApplyFolderFilter();
            SettingsService.AddDiffHistory("folder", l, r);
            RefreshDiffHistoryCombo();
            int diffCount = _allFolderItems.Count(i => i.Kind != "same");
            FolderDiffStatus.Text = $"扫描完成：共 {_allFolderItems.Count} 个文件，其中 {diffCount} 项存在差异或单侧独有。";
        }
        catch (Exception ex)
        {
            FolderDiffStatus.Text = $"扫描失败：{ex.Message}";
        }
    }

    private void OnFolderFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyFolderFilter();
    }

    private void ApplyFolderFilter()
    {
        string mode = (FolderFilterCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        FolderDiffList.ItemsSource = mode switch
        {
            "diff" => _allFolderItems.Where(i => i.Kind != "same").ToList(),
            "left" => _allFolderItems.Where(i => i.Kind == "left").ToList(),
            "right" => _allFolderItems.Where(i => i.Kind == "right").ToList(),
            "same" => _allFolderItems.Where(i => i.Kind == "same").ToList(),
            _ => _allFolderItems
        };
    }

    private void OnFolderDiffDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FolderDiffList.SelectedItem is not FolderDiffItem item) return;
        if (!File.Exists(item.LeftFullPath) || !File.Exists(item.RightFullPath)) return;

        if (TableDiffService.IsTableFile(item.LeftFullPath))
        {
            TableLeftBox.Text = item.LeftFullPath; TableRightBox.Text = item.RightFullPath;
            DiffTabs.SelectedIndex = 0;
            OnRunTableDiffClick(sender, e);
        }
        else if (IsBinaryFile(item.LeftFullPath))
        {
            HexLeftBox.Text = item.LeftFullPath; HexRightBox.Text = item.RightFullPath;
            DiffTabs.SelectedIndex = 3;
            OnRunHexDiffClick(sender, e);
        }
        else
        {
            LeftFileBox.Text = item.LeftFullPath; RightFileBox.Text = item.RightFullPath;
            DiffTabs.SelectedIndex = 1;
            OnRunTextDiffClick(sender, e);
        }
    }

    private void OnSyncLeftToRightClick(object sender, RoutedEventArgs e) => SyncSelectedFolderItems(leftToRight: true);
    private void OnSyncRightToLeftClick(object sender, RoutedEventArgs e) => SyncSelectedFolderItems(leftToRight: false);

    private void SyncSelectedFolderItems(bool leftToRight)
    {
        var selected = FolderDiffList.SelectedItems.Cast<FolderDiffItem>().ToList();
        if (selected.Count == 0)
        {
            System.Windows.MessageBox.Show("请先在列表中选中要同步的文件（可按 Ctrl/Shift 多选）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string dirLabel = leftToRight ? "右侧目录" : "左侧目录";
        var confirm = System.Windows.MessageBox.Show($"确定将选中的 {selected.Count} 个文件同步覆盖到{dirLabel}吗？", "顺压目录同步", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        int copied = DiffService.SyncFolderItems(selected, LeftDirBox.Text.Trim(), RightDirBox.Text.Trim(), leftToRight);
        FolderDiffStatus.Text = $"✅ 已同步 {copied} 个文件到{dirLabel}，正在刷新差异...";
        OnRunFolderDiffClick(this, new RoutedEventArgs());
    }

    // ==================== 3. Binary / Hex Compare ====================
    private void OnHexLeftDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        HexLeftBox.Text = paths[0];
        if (paths.Length >= 2 && File.Exists(paths[1])) HexRightBox.Text = paths[1];
        if (File.Exists(HexRightBox.Text.Trim())) OnRunHexDiffClick(sender, e);
    }

    private void OnHexRightDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        HexRightBox.Text = paths[0];
        if (File.Exists(HexLeftBox.Text.Trim())) OnRunHexDiffClick(sender, e);
    }

    private void OnPickHexLeftClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择左侧二进制文件" };
        if (dlg.ShowDialog() == true) HexLeftBox.Text = dlg.FileName;
    }

    private void OnPickHexRightClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择右侧二进制文件" };
        if (dlg.ShowDialog() == true) HexRightBox.Text = dlg.FileName;
    }

    private async void OnRunHexDiffClick(object sender, RoutedEventArgs e)
    {
        string l = HexLeftBox.Text.Trim();
        string r = HexRightBox.Text.Trim();
        if (!File.Exists(l) || !File.Exists(r))
        {
            l = LeftFileBox.Text.Trim();
            r = RightFileBox.Text.Trim();
            if (File.Exists(l)) HexLeftBox.Text = l;
            if (File.Exists(r)) HexRightBox.Text = r;
        }
        if (!File.Exists(l) || !File.Exists(r))
        {
            System.Windows.MessageBox.Show("请先选择或拖入左右两个文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var lfi = new FileInfo(l);
        var rfi = new FileInfo(r);
        HexMetaText.Text = $"左: {lfi.LastWriteTime:yyyy/MM/dd HH:mm} ({FileEntryItem.FormatBytes(lfi.Length)})  |  右: {rfi.LastWriteTime:yyyy/MM/dd HH:mm} ({FileEntryItem.FormatBytes(rfi.Length)})";
        HexDiffStatus.Text = "正在进行十六进制字节比对...";
        try
        {
            _allHexRows = await Task.Run(() => DiffService.DiffBinaryHex(l, r));
            ApplyHexFilter();
            SettingsService.AddDiffHistory("hex", l, r);
            RefreshDiffHistoryCombo();
            int diffRows = _allHexRows.Count(x => x.IsDiff);
            HexDiffStatus.Text = $"比对完成：共 {_allHexRows.Count} 行（每行 16 字节），其中 {diffRows} 行存在字节差异。";
        }
        catch (Exception ex)
        {
            HexDiffStatus.Text = $"十六进制比对失败：{ex.Message}";
        }
    }

    private void OnHexFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) ApplyHexFilter();
    }

    private void ApplyHexFilter()
    {
        _visibleHexRows = HexDiffOnlyCheck.IsChecked == true
            ? _allHexRows.Where(r => r.IsDiff).ToList()
            : _allHexRows;
        HexDiffList.ItemsSource = _visibleHexRows;
        _hexDiffIndices = _visibleHexRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff).Select(x => x.i).ToList();
        _hexDiffCursor = -1;
        HexNavText.Text = _hexDiffIndices.Count > 0 ? $"共 {_hexDiffIndices.Count} 处字节差异" : "完全一致";
    }

    private void OnNextHexDiffClick(object sender, RoutedEventArgs e) => JumpHexDiff(1);
    private void OnPrevHexDiffClick(object sender, RoutedEventArgs e) => JumpHexDiff(-1);

    private void JumpHexDiff(int delta)
    {
        if (_hexDiffIndices.Count == 0) return;
        _hexDiffCursor = _hexDiffCursor < 0
            ? (delta > 0 ? 0 : _hexDiffIndices.Count - 1)
            : (_hexDiffCursor + delta + _hexDiffIndices.Count) % _hexDiffIndices.Count;
        int idx = _hexDiffIndices[_hexDiffCursor];
        HexDiffList.SelectedIndex = idx;
        HexDiffList.ScrollIntoView(_visibleHexRows[idx]);
        HexNavText.Text = $"差异 {_hexDiffCursor + 1} / {_hexDiffIndices.Count}";
    }
}
