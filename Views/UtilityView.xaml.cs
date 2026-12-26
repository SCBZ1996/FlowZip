using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class UtilityView : UserControl, IDisposable
{
    private FileHashResult? _lastHash;
    private readonly List<string> _renamePaths = new();
    private List<RenamePreviewItem> _renamePreview = new();
    private List<(string OldPath, string NewPath)> _undoStack = new();
    private readonly CancellationTokenSource _tabCts = new();

    public void Dispose()
    {
        _tabCts.Cancel();
        _tabCts.Dispose();
    }

    public UtilityView(int initialTabIndex = 0, IEnumerable<string>? initialFiles = null)
    {
        InitializeComponent();
        ToolTabs.SelectedIndex = Math.Clamp(initialTabIndex, 0, 3);

        if (initialFiles != null)
        {
            var list = initialFiles.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (list.Count > 0)
            {
                if (initialTabIndex == 0 && File.Exists(list[0]))
                {
                    HashPathBox.Text = list[0];
                    Loaded += (_, _) => ComputeHashAsync();
                }
                else if (initialTabIndex == 1)
                {
                    UnlockPathBox.Text = list[0];
                    Loaded += (_, _) => CheckLocks();
                }
                else if (initialTabIndex == 2)
                {
                    _renamePaths.AddRange(list);
                    RefreshRenamePreview();
                }
            }
        }
    }

    // ==================== 1. Hash Checker ====================
    private void OnPickHashFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要计算哈希的文件" };
        if (dlg.ShowDialog() == true)
        {
            HashPathBox.Text = dlg.FileName;
            ComputeHashAsync();
        }
    }

    private void OnHashFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0 && File.Exists(paths[0]))
        {
            HashPathBox.Text = paths[0];
            ComputeHashAsync();
        }
    }

    private void OnComputeHashClick(object sender, RoutedEventArgs e) => ComputeHashAsync();

    private async void ComputeHashAsync()
    {
        string path = HashPathBox.Text.Trim();
        if (!File.Exists(path)) return;

        // Auto-read clipboard if it looks like a hash string (8~64 hex chars)
        try
        {
            if (string.IsNullOrWhiteSpace(ExpectedHashBox.Text) && System.Windows.Clipboard.ContainsText())
            {
                string clip = System.Windows.Clipboard.GetText().Trim();
                if (clip.Length is >= 8 and <= 64 && clip.All(c => Uri.IsHexDigit(c) || c == '-'))
                    ExpectedHashBox.Text = clip;
            }
        }
        catch { }

        HashStatusText.Text = "正在高速计算 MD5 / SHA1 / SHA256 / CRC32...";
        try
        {
            _lastHash = await FlowScheduler.RunDiskIoAsync(() => FileToolsService.ComputeHashes(path), _tabCts.Token);
            Md5Box.Text = _lastHash.Md5;
            Sha1Box.Text = _lastHash.Sha1;
            Sha256Box.Text = _lastHash.Sha256;
            Crc32Box.Text = _lastHash.Crc32;
            HashStatusText.Text = $"计算完成！文件大小：{FileEntryItem.FormatBytes(_lastHash.FileSize)}";
            UpdateHashMatchBadge();
        }
        catch (Exception ex)
        {
            HashStatusText.Text = $"计算失败：{ex.Message}";
        }
    }

    private void OnExpectedHashChanged(object sender, TextChangedEventArgs e) => UpdateHashMatchBadge();

    private void UpdateHashMatchBadge()
    {
        if (_lastHash == null || string.IsNullOrWhiteSpace(ExpectedHashBox.Text))
        {
            HashMatchBadge.Text = string.Empty;
            return;
        }
        string? match = _lastHash.MatchAgainst(ExpectedHashBox.Text);
        if (match != null)
        {
            HashMatchBadge.Text = $"✅ {match}";
            HashMatchBadge.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
        }
        else
        {
            HashMatchBadge.Text = "❌ 不匹配";
            HashMatchBadge.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
    }

    private void OnCopyMd5Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(Md5Box.Text)) System.Windows.Clipboard.SetText(Md5Box.Text); }
    private void OnCopySha1Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(Sha1Box.Text)) System.Windows.Clipboard.SetText(Sha1Box.Text); }
    private void OnCopySha256Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(Sha256Box.Text)) System.Windows.Clipboard.SetText(Sha256Box.Text); }
    private void OnCopyCrc32Click(object sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(Crc32Box.Text)) System.Windows.Clipboard.SetText(Crc32Box.Text); }

    // ==================== 2. File Unlocker ====================
    private void OnPickUnlockFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择被占用的文件" };
        if (dlg.ShowDialog() == true)
        {
            UnlockPathBox.Text = dlg.FileName;
            CheckLocks();
        }
    }

    private void OnUnlockFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0)
        {
            UnlockPathBox.Text = paths[0];
            CheckLocks();
        }
    }

    private void OnCheckLocksClick(object sender, RoutedEventArgs e) => CheckLocks();

    private void CheckLocks()
    {
        string path = UnlockPathBox.Text.Trim();
        if (!File.Exists(path) && !Directory.Exists(path)) return;

        var locks = FileToolsService.FindLockingProcesses(path);
        LockProcessList.ItemsSource = locks;
        UnlockStatusText.Text = locks.Count == 0
            ? "✅ 未发现任何进程锁定此文件（可直接删除或移动）。"
            : $"⚠️ 检测到 {locks.Count} 个进程正在占用此文件！";
    }

    private void OnKillSelectedLockClick(object sender, RoutedEventArgs e)
    {
        if (LockProcessList.SelectedItem is not LockingProcessInfo info)
        {
            System.Windows.MessageBox.Show("请先选中一个占用进程。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            $"确定要结束进程「{info.ProcessName}」(PID: {info.Pid}) 以解除文件占用吗？",
            "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            FileToolsService.KillProcess(info.Pid);
            CheckLocks();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"结束进程失败（可能需要管理员权限）：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ==================== 3. Batch Rename ====================
    private void OnAddRenameFilesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要批量重命名的文件", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (string f in dlg.FileNames)
            if (!_renamePaths.Contains(f)) _renamePaths.Add(f);
        RefreshRenamePreview();
    }

    private void OnRenameFilesDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
        {
            foreach (string p in paths)
                if (!_renamePaths.Contains(p)) _renamePaths.Add(p);
            RefreshRenamePreview();
        }
    }

    private void OnClearRenameClick(object sender, RoutedEventArgs e)
    {
        _renamePaths.Clear();
        RefreshRenamePreview();
    }

    private void OnRenameRuleChanged(object sender, RoutedEventArgs e) => RefreshRenamePreview();

    private void RefreshRenamePreview()
    {
        if (RenamePreviewList == null) return;
        _renamePreview = FileToolsService.BuildRenamePreview(
            _renamePaths,
            FindBox.Text,
            ReplaceBox.Text,
            RegexCheck.IsChecked == true,
            PrefixBox.Text,
            SuffixBox.Text,
            SeqCheck.IsChecked == true,
            startNumber: 1,
            padDigits: 3);
        RenamePreviewList.ItemsSource = _renamePreview;
        int toChange = _renamePreview.Count(i => i.Status == "待重命名");
        RenameStatusText.Text = $"共 {_renamePreview.Count} 项，其中 {toChange} 项将被重命名。";
    }

    private void OnExecuteRenameClick(object sender, RoutedEventArgs e)
    {
        if (_renamePreview.Any(i => i.Status.Contains("冲突")))
        {
            System.Windows.MessageBox.Show("存在重名冲突，请调整命名规则后再执行。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var applied = FileToolsService.ExecuteBatchRename(_renamePreview);
            if (applied.Count == 0) return;

            _undoStack = applied;
            UndoRenameBtn.IsEnabled = true;

            // Update list paths to new paths
            _renamePaths.Clear();
            _renamePaths.AddRange(_renamePreview.Select(p => p.Status == "待重命名" ? p.NewPath : p.OriginalPath));
            RefreshRenamePreview();
            RenameStatusText.Text = $"✅ 已成功重命名 {applied.Count} 项！如不满意可点击「撤销上次改名」。";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"重命名失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnUndoRenameClick(object sender, RoutedEventArgs e)
    {
        if (_undoStack.Count == 0) return;
        try
        {
            FileToolsService.UndoBatchRename(_undoStack);
            _renamePaths.Clear();
            _renamePaths.AddRange(_undoStack.Select(u => u.OldPath));
            _undoStack.Clear();
            UndoRenameBtn.IsEnabled = false;
            RefreshRenamePreview();
            RenameStatusText.Text = "↩ 已撤销上次批量重命名。";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"撤销失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ==================== 4. Large File Split & Join ====================
    private void OnSplitFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0 && File.Exists(paths[0]))
        {
            if (paths[0].Contains(".part", StringComparison.OrdinalIgnoreCase))
                JoinFilePathBox.Text = paths[0];
            else
                SplitFilePathBox.Text = paths[0];
        }
    }

    private void OnPickSplitFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要切分的大文件" };
        if (dlg.ShowDialog() == true) SplitFilePathBox.Text = dlg.FileName;
    }

    private void OnPickJoinFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择 .part001 分卷文件", Filter = "分卷文件 (*.part*)|*.part*|所有文件 (*.*)|*.*" };
        if (dlg.ShowDialog() == true) JoinFilePathBox.Text = dlg.FileName;
    }

    private async void OnExecuteSplitClick(object sender, RoutedEventArgs e)
    {
        string path = SplitFilePathBox.Text.Trim();
        if (!File.Exists(path)) { System.Windows.MessageBox.Show("请先选择要切分的文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (!int.TryParse(SplitChunkMbBox.Text.Trim(), out int mb) || mb < 1) mb = 95;
        string outDir = Path.Combine(Path.GetDirectoryName(path) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(path)}_Split_{mb}MB");
        SplitStatusText.Text = $"正在按每片 {mb} MB 流式切分...";
        try
        {
            int parts = await FlowScheduler.RunDiskIoAsync(() => FileOpsService.SplitFile(path, mb, outDir, _tabCts.Token), _tabCts.Token);
            SplitStatusText.Text = $"✅ 切分完成！共生成 {parts} 个分卷：{outDir}";
            System.Diagnostics.Process.Start("explorer.exe", outDir);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SplitStatusText.Text = "切分失败"; System.Windows.MessageBox.Show($"切分失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnExecuteJoinClick(object sender, RoutedEventArgs e)
    {
        string path = JoinFilePathBox.Text.Trim();
        if (!File.Exists(path)) { System.Windows.MessageBox.Show("请先选择 .part001 分卷文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        string outDir = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory;
        SplitStatusText.Text = "正在无损流式合并全部分卷...";
        try
        {
            string outFile = await FlowScheduler.RunDiskIoAsync(() => FileOpsService.JoinSplitFiles(path, outDir, _tabCts.Token), _tabCts.Token);
            SplitStatusText.Text = $"✅ 合并完成：{outFile}";
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{outFile}\"");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SplitStatusText.Text = "合并失败"; System.Windows.MessageBox.Show($"合并失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
