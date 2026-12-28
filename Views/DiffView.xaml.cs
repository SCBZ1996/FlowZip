using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class DiffView : UserControl
{
    private string _ribbonFilter = "diff"; // "all" | "diff" | "same"
    private int _activeModeIndex; // 0=Table, 1=Text, 2=Folder, 3=Hex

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
    private int _diffRunSeq;

    public DiffView()
    {
        InitializeComponent();
        RefreshDiffHistoryCombo();
    }

    // ==================== Unified BC5 Top Ribbon Actions ====================
    private void SetRibbonFilter(string mode)
    {
        _ribbonFilter = mode;
        var activeStyle = (Style)FindResource("BcRibbonBtnActive");
        var normalStyle = (Style)FindResource("BcRibbonBtn");
        BtnFilterAll.Style = mode == "all" ? activeStyle : normalStyle;
        BtnFilterDiff.Style = mode == "diff" ? activeStyle : normalStyle;
        BtnFilterSame.Style = mode == "same" ? activeStyle : normalStyle;
        ApplyActiveTabFilter();
    }

    private void OnRibbonFilterAllClick(object sender, RoutedEventArgs e) => SetRibbonFilter("all");
    private void OnRibbonFilterDiffClick(object sender, RoutedEventArgs e) => SetRibbonFilter("diff");
    private void OnRibbonFilterSameClick(object sender, RoutedEventArgs e) => SetRibbonFilter("same");

    private void OnModeTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && int.TryParse(btn.Tag?.ToString(), out int idx))
            SelectModeTab(idx);
    }

    private void SelectModeTab(int index)
    {
        _activeModeIndex = index;
        PaneTable.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PaneText.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PaneFolder.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PaneHex.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

        var activeStyle = (Style)FindResource("BcRibbonBtnActive");
        var normalStyle = (Style)FindResource("BcRibbonBtn");
        ModeTabTable.Style = index == 0 ? activeStyle : normalStyle;
        ModeTabText.Style = index == 1 ? activeStyle : normalStyle;
        ModeTabFolder.Style = index == 2 ? activeStyle : normalStyle;
        ModeTabHex.Style = index == 3 ? activeStyle : normalStyle;
        ApplyActiveTabFilter();
    }

    private void ApplyActiveTabFilter()
    {
        switch (_activeModeIndex)
        {
            case 0: ApplyTableFilter(); break;
            case 1: ApplyTextFilter(); break;
            case 2: ApplyFolderFilter(); break;
            case 3: ApplyHexFilter(); break;
        }
    }

    private void OnRibbonNextDiffClick(object sender, RoutedEventArgs e)
    {
        switch (_activeModeIndex)
        {
            case 0: JumpTableDiff(1); break;
            case 1: JumpDiff(1); break;
            case 3: JumpHexDiff(1); break;
        }
    }

    private void OnRibbonPrevDiffClick(object sender, RoutedEventArgs e)
    {
        switch (_activeModeIndex)
        {
            case 0: JumpTableDiff(-1); break;
            case 1: JumpDiff(-1); break;
            case 3: JumpHexDiff(-1); break;
        }
    }

    private void OnRibbonSwapClick(object sender, RoutedEventArgs e)
    {
        switch (_activeModeIndex)
        {
            case 0:
                (TableLeftBox.Text, TableRightBox.Text) = (TableRightBox.Text, TableLeftBox.Text);
                if (File.Exists(TableLeftBox.Text.Trim()) && File.Exists(TableRightBox.Text.Trim())) OnRunTableDiffClick(sender, e);
                break;
            case 1:
                (LeftFileBox.Text, RightFileBox.Text) = (RightFileBox.Text, LeftFileBox.Text);
                if (File.Exists(LeftFileBox.Text.Trim()) && File.Exists(RightFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
                break;
            case 2:
                (LeftDirBox.Text, RightDirBox.Text) = (RightDirBox.Text, LeftDirBox.Text);
                if (Directory.Exists(LeftDirBox.Text.Trim()) && Directory.Exists(RightDirBox.Text.Trim())) OnRunFolderDiffClick(sender, e);
                break;
            case 3:
                (HexLeftBox.Text, HexRightBox.Text) = (HexRightBox.Text, HexLeftBox.Text);
                if (File.Exists(HexLeftBox.Text.Trim()) && File.Exists(HexRightBox.Text.Trim())) OnRunHexDiffClick(sender, e);
                break;
        }
    }

    private void OnRibbonReloadClick(object sender, RoutedEventArgs e)
    {
        switch (_activeModeIndex)
        {
            case 0: OnRunTableDiffClick(sender, e); break;
            case 1: OnRunTextDiffClick(sender, e); break;
            case 2: OnRunFolderDiffClick(sender, e); break;
            case 3: OnRunHexDiffClick(sender, e); break;
        }
    }

    // ==================== BC5 Left-Edge Overview Diff Minimap ====================
    private static void DrawMinimap(Canvas canvas, int totalCount, IEnumerable<(int Index, string ColorHex)> diffMarks)
    {
        canvas.Children.Clear();
        if (totalCount <= 0 || canvas.ActualHeight < 10) return;
        double h = canvas.ActualHeight;
        double w = Math.Max(8, canvas.ActualWidth);
        int lastY = -999;

        foreach (var (idx, hex) in diffMarks)
        {
            int y = (int)Math.Floor((double)idx / totalCount * h);
            if (y - lastY < 2) continue; // coalesce dense adjacent ticks for 60fps rendering
            lastY = y;
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = w,
                Height = Math.Max(2, Math.Min(6, h / Math.Max(1, totalCount))),
                Fill = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex))
            };
            Canvas.SetTop(rect, y);
            canvas.Children.Add(rect);
        }
    }

    private void OnTableMinimapSizeChanged(object sender, SizeChangedEventArgs e) => RedrawTableMinimap();
    private void OnTextMinimapSizeChanged(object sender, SizeChangedEventArgs e) => RedrawTextMinimap();
    private void OnHexMinimapSizeChanged(object sender, SizeChangedEventArgs e) => RedrawHexMinimap();

    private void RedrawTableMinimap() => DrawMinimap(TableMinimapCanvas, _visibleTableRows.Count,
        _visibleTableRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff)
            .Select(x => (x.i, x.r.Kind == "added" ? "#10B981" : x.r.Kind == "removed" ? "#EF4444" : "#F59E0B")));

    private void RedrawTextMinimap() => DrawMinimap(TextMinimapCanvas, _visibleTextRows.Count,
        _visibleTextRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff)
            .Select(x => (x.i, x.r.Kind == "added" ? "#10B981" : x.r.Kind == "removed" ? "#EF4444" : "#F59E0B")));

    private void RedrawHexMinimap() => DrawMinimap(HexMinimapCanvas, _visibleHexRows.Count,
        _visibleHexRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff).Select(x => (x.i, "#EF4444")));

    private void OnTableMinimapClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => JumpListByMinimapClick(TableMinimapCanvas, TableDiffList, _visibleTableRows, e);

    private void OnTextMinimapClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => JumpListByMinimapClick(TextMinimapCanvas, TextDiffList, _visibleTextRows, e);

    private void OnHexMinimapClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => JumpListByMinimapClick(HexMinimapCanvas, HexDiffList, _visibleHexRows, e);

    private static void JumpListByMinimapClick<T>(Canvas canvas, System.Windows.Controls.ListView listView, List<T> rows, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (rows.Count == 0 || canvas.ActualHeight <= 0) return;
        double ratio = Math.Clamp(e.GetPosition(canvas).Y / canvas.ActualHeight, 0, 1);
        int idx = Math.Clamp((int)(ratio * (rows.Count - 1)), 0, rows.Count - 1);
        listView.SelectedIndex = idx;
        listView.ScrollIntoView(rows[idx]);
    }

    private static string FormatFileMeta(string path)
    {
        if (!File.Exists(path)) return "未选择文件";
        var fi = new FileInfo(path);
        return $"{fi.LastWriteTime:yyyy/MM/dd HH:mm:ss}  ·  {FileEntryItem.FormatBytes(fi.Length)} ({fi.Length:N0} 字节)";
    }

    // ==================== Diff History ====================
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
                SelectModeTab(0);
                OnRunTableDiffClick(sender, e);
                break;
            case "folder":
                if (!Directory.Exists(item.LeftPath) || !Directory.Exists(item.RightPath)) { FolderDiffStatus.Text = "⚠️ 该历史记录中的目录已不存在。"; return; }
                LeftDirBox.Text = item.LeftPath; RightDirBox.Text = item.RightPath;
                SelectModeTab(2);
                OnRunFolderDiffClick(sender, e);
                break;
            case "hex":
                if (!File.Exists(item.LeftPath) || !File.Exists(item.RightPath)) { HexDiffStatus.Text = "⚠️ 该历史记录中的文件已不存在。"; return; }
                HexLeftBox.Text = item.LeftPath; HexRightBox.Text = item.RightPath;
                SelectModeTab(3);
                OnRunHexDiffClick(sender, e);
                break;
            default:
                if (!File.Exists(item.LeftPath) || !File.Exists(item.RightPath)) { TextDiffStatus.Text = "⚠️ 该历史记录中的文件已不存在。"; return; }
                LeftFileBox.Text = item.LeftPath; RightFileBox.Text = item.RightPath;
                SelectModeTab(1);
                OnRunTextDiffClick(sender, e);
                break;
        }
    }

    private void OnClearDiffHistoryClick(object sender, RoutedEventArgs e)
    {
        SettingsService.ClearDiffHistory();
        RefreshDiffHistoryCombo();
    }

    // ==================== Smart Unified Drag & Drop Routing ====================
    private static bool IsBinaryFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".bytes" or ".dll" or ".exe" or ".bin" or ".dat" or ".so" or ".o" or ".pdb" or ".zip" or ".7z" or ".rar" or ".png" or ".jpg" or ".webp" or ".mp4" or ".pdf";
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

    private void OnDiffDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;

        var dirs = paths.Where(Directory.Exists).ToList();
        var files = paths.Where(File.Exists).ToList();

        if (dirs.Count > 0 && files.Count == 0)
        {
            SelectModeTab(2);
            if (dirs.Count >= 2) { LeftDirBox.Text = dirs[0]; RightDirBox.Text = dirs[1]; OnRunFolderDiffClick(sender, e); }
            else if (string.IsNullOrWhiteSpace(LeftDirBox.Text) || !Directory.Exists(LeftDirBox.Text.Trim())) LeftDirBox.Text = dirs[0];
            else { RightDirBox.Text = dirs[0]; OnRunFolderDiffClick(sender, e); }
            return;
        }
        if (files.Count == 0) return;

        if (files.Any(TableDiffService.IsTableFile))
        {
            SelectModeTab(0);
            if (files.Count >= 2) { TableLeftBox.Text = files[0]; TableRightBox.Text = files[1]; OnRunTableDiffClick(sender, e); }
            else if (string.IsNullOrWhiteSpace(TableLeftBox.Text) || !File.Exists(TableLeftBox.Text.Trim())) TableLeftBox.Text = files[0];
            else { TableRightBox.Text = files[0]; OnRunTableDiffClick(sender, e); }
            return;
        }

        if (files.Any(IsBinaryFile) || _activeModeIndex == 3)
        {
            SelectModeTab(3);
            if (files.Count >= 2) { HexLeftBox.Text = files[0]; HexRightBox.Text = files[1]; OnRunHexDiffClick(sender, e); }
            else if (string.IsNullOrWhiteSpace(HexLeftBox.Text) || !File.Exists(HexLeftBox.Text.Trim())) HexLeftBox.Text = files[0];
            else { HexRightBox.Text = files[0]; OnRunHexDiffClick(sender, e); }
            return;
        }

        SelectModeTab(1);
        if (files.Count >= 2) { LeftFileBox.Text = files[0]; RightFileBox.Text = files[1]; OnRunTextDiffClick(sender, e); }
        else if (string.IsNullOrWhiteSpace(LeftFileBox.Text) || !File.Exists(LeftFileBox.Text.Trim())) LeftFileBox.Text = files[0];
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

        TableLeftMeta.Text = FormatFileMeta(l);
        TableRightMeta.Text = FormatFileMeta(r);
        string? selectedSheet = TableSheetCombo.SelectedItem as string;
        bool alignKey = ((TableAlignCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "key") == "key";
        bool ignoreWs = TableIgnoreWsCheck.IsChecked == true;
        bool ignoreCase = TableIgnoreCaseCheck.IsChecked == true;

        int seq = Interlocked.Increment(ref _diffRunSeq);
        TableDiffStatus.Text = "正在免 Office 解析工作簿并按主键比对单元格差异...";
        try
        {
            var diff = await Task.Run(() => TableDiffService.CompareTables(l, r, selectedSheet, alignKey, ignoreWs, ignoreCase));
            if (seq != Volatile.Read(ref _diffRunSeq)) return;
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
        catch (Exception ex) { TableDiffStatus.Text = $"表格比对失败：{ex.Message}"; }
    }

    private void OnTableSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) ApplyTableFilter();
    }

    private void ApplyTableFilter()
    {
        if (_lastTableDiff == null) return;
        string q = TableSearchBox.Text.Trim();
        IEnumerable<TableDiffRow> seq = _ribbonFilter switch
        {
            "diff" => _lastTableDiff.Rows.Where(r => r.IsDiff),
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
        _tableDiffIndices = _visibleTableRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff).Select(x => x.i).ToList();
        _tableDiffCursor = -1;
        GlobalDiffBadge.Text = _tableDiffIndices.Count > 0 ? $"≠ {_tableDiffIndices.Count} 处表格差异" : "✅ 表格一致";
        CellDiffDetailList.ItemsSource = null;
        RedrawTableMinimap();
    }

    private void JumpTableDiff(int delta)
    {
        if (_tableDiffIndices.Count == 0) return;
        _tableDiffCursor = _tableDiffCursor < 0
            ? (delta > 0 ? 0 : _tableDiffIndices.Count - 1)
            : (_tableDiffCursor + delta + _tableDiffIndices.Count) % _tableDiffIndices.Count;
        int idx = _tableDiffIndices[_tableDiffCursor];
        TableDiffList.SelectedIndex = idx;
        TableDiffList.ScrollIntoView(_visibleTableRows[idx]);
        GlobalDiffBadge.Text = $"差异 {_tableDiffCursor + 1} / {_tableDiffIndices.Count}";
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
        if (TableDiffService.IsTableFile(paths[0]) || IsBinaryFile(paths[0])) { OnDiffDrop(sender, e); return; }
        LeftFileBox.Text = paths[0];
        if (paths.Length >= 2 && File.Exists(paths[1])) RightFileBox.Text = paths[1];
        if (File.Exists(RightFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
    }

    private void OnRightFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0 || !File.Exists(paths[0])) return;
        e.Handled = true;
        if (TableDiffService.IsTableFile(paths[0]) || IsBinaryFile(paths[0])) { OnDiffDrop(sender, e); return; }
        RightFileBox.Text = paths[0];
        if (File.Exists(LeftFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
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
        if (TableDiffService.IsTableFile(l) || TableDiffService.IsTableFile(r))
        {
            TableLeftBox.Text = l; TableRightBox.Text = r; SelectModeTab(0); OnRunTableDiffClick(sender, e); return;
        }
        if (IsBinaryFile(l) || IsBinaryFile(r))
        {
            HexLeftBox.Text = l; HexRightBox.Text = r; SelectModeTab(3); OnRunHexDiffClick(sender, e); return;
        }

        TextLeftMeta.Text = FormatFileMeta(l);
        TextRightMeta.Text = FormatFileMeta(r);
        bool ignoreWs = IgnoreWsCheck.IsChecked == true;
        bool ignoreCase = IgnoreCaseCheck.IsChecked == true;
        int seq = Interlocked.Increment(ref _diffRunSeq);
        TextDiffStatus.Text = "正在计算双栏行级差异...";
        try
        {
            int added = 0, removed = 0, changed = 0;
            var rows = await Task.Run(() => DiffService.DiffTextSideBySide(l, r, ignoreWs, ignoreCase, out added, out removed, out changed));
            if (seq != Volatile.Read(ref _diffRunSeq)) return;
            _allTextRows = rows;
            ApplyTextFilter();
            SettingsService.AddDiffHistory("text", l, r);
            RefreshDiffHistoryCombo();
            TextDiffStatus.Text = $"对比完成：修改 ≠{changed} 处 · 新增 +{added} 行 · 删除 -{removed} 行 · 总计 {_allTextRows.Count} 行";
        }
        catch (Exception ex) { TextDiffStatus.Text = $"对比失败：{ex.Message}"; }
    }

    private void ApplyTextFilter()
    {
        _visibleTextRows = _ribbonFilter switch
        {
            "diff" => _allTextRows.Where(r => r.IsDiff).ToList(),
            "same" => _allTextRows.Where(r => !r.IsDiff).ToList(),
            _ => _allTextRows
        };
        TextDiffList.ItemsSource = _visibleTextRows;
        _diffRowIndices = _visibleTextRows.Select((r, idx) => (r, idx)).Where(x => x.r.IsDiff).Select(x => x.idx).ToList();
        _currentDiffCursor = -1;
        GlobalDiffBadge.Text = _diffRowIndices.Count > 0 ? $"≠ {_diffRowIndices.Count} 处文本差异" : "✅ 文本一致";
        RedrawTextMinimap();
    }

    private void JumpDiff(int delta)
    {
        if (_diffRowIndices.Count == 0) return;
        _currentDiffCursor = _currentDiffCursor < 0
            ? (delta > 0 ? 0 : _diffRowIndices.Count - 1)
            : (_currentDiffCursor + delta + _diffRowIndices.Count) % _diffRowIndices.Count;
        int rowIndex = _diffRowIndices[_currentDiffCursor];
        TextDiffList.SelectedIndex = rowIndex;
        TextDiffList.ScrollIntoView(_visibleTextRows[rowIndex]);
        GlobalDiffBadge.Text = $"差异 {_currentDiffCursor + 1} / {_diffRowIndices.Count}";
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
        catch (Exception ex) { System.Windows.MessageBox.Show($"合并写入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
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
        int seq = Interlocked.Increment(ref _diffRunSeq);
        FolderDiffStatus.Text = "正在比对双目录文件哈希...";
        try
        {
            var items = await Task.Run(() => DiffService.DiffFolders(l, r));
            if (seq != Volatile.Read(ref _diffRunSeq)) return;
            _allFolderItems = items;
            ApplyFolderFilter();
            SettingsService.AddDiffHistory("folder", l, r);
            RefreshDiffHistoryCombo();
            int diffCount = _allFolderItems.Count(i => i.Kind != "same");
            FolderDiffStatus.Text = $"扫描完成：共 {_allFolderItems.Count} 个文件，其中 {diffCount} 项存在差异或单侧独有。";
        }
        catch (Exception ex) { FolderDiffStatus.Text = $"扫描失败：{ex.Message}"; }
    }

    private void ApplyFolderFilter()
    {
        var list = _ribbonFilter switch
        {
            "diff" => _allFolderItems.Where(i => i.Kind != "same").ToList(),
            "same" => _allFolderItems.Where(i => i.Kind == "same").ToList(),
            _ => _allFolderItems
        };
        FolderDiffList.ItemsSource = list;
        int diffCount = _allFolderItems.Count(i => i.Kind != "same");
        GlobalDiffBadge.Text = diffCount > 0 ? $"≠ {diffCount} 项目录差异" : "✅ 目录一致";
    }

    private void OnFolderDiffDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FolderDiffList.SelectedItem is not FolderDiffItem item) return;
        if (!File.Exists(item.LeftFullPath) || !File.Exists(item.RightFullPath)) return;

        if (TableDiffService.IsTableFile(item.LeftFullPath))
        {
            TableLeftBox.Text = item.LeftFullPath; TableRightBox.Text = item.RightFullPath;
            SelectModeTab(0); OnRunTableDiffClick(sender, e);
        }
        else if (IsBinaryFile(item.LeftFullPath))
        {
            HexLeftBox.Text = item.LeftFullPath; HexRightBox.Text = item.RightFullPath;
            SelectModeTab(3); OnRunHexDiffClick(sender, e);
        }
        else
        {
            LeftFileBox.Text = item.LeftFullPath; RightFileBox.Text = item.RightFullPath;
            SelectModeTab(1); OnRunTextDiffClick(sender, e);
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
            System.Windows.MessageBox.Show("请先选择或拖入左右两个文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        HexLeftMeta.Text = FormatFileMeta(l);
        HexRightMeta.Text = FormatFileMeta(r);
        int seq = Interlocked.Increment(ref _diffRunSeq);
        HexDiffStatus.Text = "正在进行十六进制字节比对...";
        try
        {
            var rows = await Task.Run(() => DiffService.DiffBinaryHex(l, r));
            if (seq != Volatile.Read(ref _diffRunSeq)) return;
            _allHexRows = rows;
            ApplyHexFilter();
            SettingsService.AddDiffHistory("hex", l, r);
            RefreshDiffHistoryCombo();
            int diffRows = _allHexRows.Count(x => x.IsDiff);
            HexDiffStatus.Text = $"比对完成：共 {_allHexRows.Count} 行（每行 16 字节），其中 {diffRows} 行存在字节差异。";
        }
        catch (Exception ex) { HexDiffStatus.Text = $"十六进制比对失败：{ex.Message}"; }
    }

    private void ApplyHexFilter()
    {
        _visibleHexRows = _ribbonFilter switch
        {
            "diff" => _allHexRows.Where(r => r.IsDiff).ToList(),
            "same" => _allHexRows.Where(r => !r.IsDiff).ToList(),
            _ => _allHexRows
        };
        HexDiffList.ItemsSource = _visibleHexRows;
        _hexDiffIndices = _visibleHexRows.Select((r, i) => (r, i)).Where(x => x.r.IsDiff).Select(x => x.i).ToList();
        _hexDiffCursor = -1;
        GlobalDiffBadge.Text = _hexDiffIndices.Count > 0 ? $"≠ {_hexDiffIndices.Count} 处字节差异" : "✅ 字节一致";
        RedrawHexMinimap();
    }

    private void JumpHexDiff(int delta)
    {
        if (_hexDiffIndices.Count == 0) return;
        _hexDiffCursor = _hexDiffCursor < 0
            ? (delta > 0 ? 0 : _hexDiffIndices.Count - 1)
            : (_hexDiffCursor + delta + _hexDiffIndices.Count) % _hexDiffIndices.Count;
        int idx = _hexDiffIndices[_hexDiffCursor];
        HexDiffList.SelectedIndex = idx;
        HexDiffList.ScrollIntoView(_visibleHexRows[idx]);
        GlobalDiffBadge.Text = $"差异 {_hexDiffCursor + 1} / {_hexDiffIndices.Count}";
    }
}
