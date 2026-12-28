using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class DiffView : UserControl
{
    private List<SideBySideDiffRow> _allTextRows = new();
    private List<SideBySideDiffRow> _visibleTextRows = new();
    private List<int> _diffRowIndices = new();
    private int _currentDiffCursor = -1;

    private List<FolderDiffItem> _allFolderItems = new();
    private List<HexDiffRow> _allHexRows = new();

    public DiffView()
    {
        InitializeComponent();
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

    private void OnLeftFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;
        if (File.Exists(paths[0]))
        {
            LeftFileBox.Text = paths[0];
            if (paths.Length >= 2 && File.Exists(paths[1])) RightFileBox.Text = paths[1];
            if (File.Exists(RightFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
            else TextDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(paths[0])}，再拖入右侧文件即可自动对比。";
        }
    }

    private void OnRightFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;
        if (File.Exists(paths[0]))
        {
            RightFileBox.Text = paths[0];
            if (File.Exists(LeftFileBox.Text.Trim())) OnRunTextDiffClick(sender, e);
            else TextDiffStatus.Text = $"已放入右侧文件：{Path.GetFileName(paths[0])}，再拖入左侧文件即可自动对比。";
        }
    }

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
            else FolderDiffStatus.Text = $"已放入左侧目录：{dir}，再拖入右侧目录即可自动扫描差异。";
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
            else FolderDiffStatus.Text = $"已放入右侧目录：{dir}，再拖入左侧目录即可自动扫描差异。";
        }
    }

    private void OnDiffDrop(object sender, System.Windows.DragEventArgs e)
    {
        var paths = ExtractDroppedPaths(e);
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;

        var dirs = paths.Where(Directory.Exists).ToList();
        var files = paths.Where(File.Exists).ToList();

        if (dirs.Count > 0 && files.Count == 0)
        {
            DiffTabs.SelectedIndex = 1;
            if (dirs.Count >= 2)
            {
                LeftDirBox.Text = dirs[0];
                RightDirBox.Text = dirs[1];
                OnRunFolderDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(LeftDirBox.Text) || !Directory.Exists(LeftDirBox.Text.Trim()))
            {
                LeftDirBox.Text = dirs[0];
                FolderDiffStatus.Text = $"已放入左侧目录：{dirs[0]}，再拖入第二个目录即自动对比。";
            }
            else
            {
                RightDirBox.Text = dirs[0];
                OnRunFolderDiffClick(sender, e);
            }
            return;
        }

        if (files.Count > 0)
        {
            if (DiffTabs.SelectedIndex == 1) DiffTabs.SelectedIndex = 0;
            if (files.Count >= 2)
            {
                LeftFileBox.Text = files[0];
                RightFileBox.Text = files[1];
                if (DiffTabs.SelectedIndex == 2) OnRunHexDiffClick(sender, e);
                else OnRunTextDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(LeftFileBox.Text) || !File.Exists(LeftFileBox.Text.Trim()))
            {
                LeftFileBox.Text = files[0];
                TextDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(files[0])}，再拖入第二个文件即自动对比。";
            }
            else
            {
                RightFileBox.Text = files[0];
                if (DiffTabs.SelectedIndex == 2) OnRunHexDiffClick(sender, e);
                else OnRunTextDiffClick(sender, e);
            }
        }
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

        bool ignoreWs = IgnoreWsCheck.IsChecked == true;
        bool ignoreCase = IgnoreCaseCheck.IsChecked == true;
        TextDiffStatus.Text = "正在计算双栏行级差异...";
        try
        {
            int added = 0, removed = 0, changed = 0;
            _allTextRows = await Task.Run(() => DiffService.DiffTextSideBySide(l, r, ignoreWs, ignoreCase, out added, out removed, out changed));
            ApplyTextFilter();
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
        _diffRowIndices = _visibleTextRows
            .Select((r, idx) => (r, idx))
            .Where(x => x.r.IsDiff)
            .Select(x => x.idx)
            .ToList();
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
            else if (sourceHasLine)
            {
                lines.Add(sourceText);
            }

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
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出 Beyond Compare 风格 HTML 对比报告",
            FileName = "FlowZip_DiffReport.html",
            Filter = "HTML 报告 (*.html)|*.html"
        };
        if (dlg.ShowDialog() == true)
        {
            DiffService.ExportDiffHtmlReport(LeftFileBox.Text.Trim(), RightFileBox.Text.Trim(), _allTextRows, dlg.FileName);
            TextDiffStatus.Text = $"✅ 已导出对比报告：{dlg.FileName}";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
    }

    // ==================== Folder Compare & Sync ====================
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
        var filtered = mode switch
        {
            "diff" => _allFolderItems.Where(i => i.Kind != "same").ToList(),
            "left" => _allFolderItems.Where(i => i.Kind == "left").ToList(),
            "right" => _allFolderItems.Where(i => i.Kind == "right").ToList(),
            "same" => _allFolderItems.Where(i => i.Kind == "same").ToList(),
            _ => _allFolderItems
        };
        FolderDiffList.ItemsSource = filtered;
    }

    private void OnFolderDiffDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FolderDiffList.SelectedItem is not FolderDiffItem item) return;
        if (File.Exists(item.LeftFullPath) && File.Exists(item.RightFullPath))
        {
            LeftFileBox.Text = item.LeftFullPath;
            RightFileBox.Text = item.RightFullPath;
            DiffTabs.SelectedIndex = 0;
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
        var confirm = System.Windows.MessageBox.Show(
            $"确定将选中的 {selected.Count} 个文件同步覆盖到{dirLabel}吗？",
            "顺压目录同步", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        int copied = DiffService.SyncFolderItems(selected, LeftDirBox.Text.Trim(), RightDirBox.Text.Trim(), leftToRight);
        FolderDiffStatus.Text = $"✅ 已同步 {copied} 个文件到{dirLabel}，正在刷新差异...";
        OnRunFolderDiffClick(this, new RoutedEventArgs());
    }

    // ==================== Binary / Hex Compare ====================
    private async void OnRunHexDiffClick(object sender, RoutedEventArgs e)
    {
        string l = LeftFileBox.Text.Trim();
        string r = RightFileBox.Text.Trim();
        if (!File.Exists(l) || !File.Exists(r))
        {
            System.Windows.MessageBox.Show("请先在「双栏文本」页签选择或拖入左右两个文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        HexDiffStatus.Text = "正在进行十六进制字节比对...";
        try
        {
            _allHexRows = await Task.Run(() => DiffService.DiffBinaryHex(l, r));
            ApplyHexFilter();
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
        HexDiffList.ItemsSource = HexDiffOnlyCheck.IsChecked == true
            ? _allHexRows.Where(r => r.IsDiff).ToList()
            : _allHexRows;
    }
}
