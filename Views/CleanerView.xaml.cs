using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class CleanerView : UserControl, IDisposable
{
    private DiskScanReport? _lastReport;
    private List<OrganizePlanItem> _organizePlan = new();
    private List<(string OldPath, string NewPath)> _organizeUndoStack = new();
    private CancellationTokenSource? _scanCts;

    public void Dispose()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
    }

    public CleanerView(string? initialDir = null)
    {
        InitializeComponent();
        string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        DirBox.Text = !string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)
            ? initialDir
            : (Directory.Exists(dl) ? dl : Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
    }

    private void OnPickFolderClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择要扫描分析的文件夹",
            UseDescriptionForTitle = true,
            SelectedPath = DirBox.Text
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            DirBox.Text = dlg.SelectedPath;
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        string dir = DirBox.Text.Trim();
        if (!Directory.Exists(dir))
        {
            System.Windows.MessageBox.Show("目录不存在，请重新选择。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ScanBtn.IsEnabled = false;
        StatusText.Text = "正在扫描中...";
        var progress = new Progress<string>(msg => StatusText.Text = msg);

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        try
        {
            _lastReport = await FlowScheduler.RunDiskIoAsync(() => DiskAnalyzerService.ScanDirectory(dir, progress, ct), ct);
            DupListView.ItemsSource = _lastReport.Duplicates;
            LargeListView.ItemsSource = _lastReport.LargestFiles;
            EmptyFoldersList.ItemsSource = _lastReport.EmptyFolders;

            DupSummaryText.Text = $"发现 {_lastReport.Duplicates.Count} 个重复条目，清理多余副本可释放 {FileEntryItem.FormatBytes(_lastReport.ReclaimableDuplicateBytes)}";
            EmptySummaryText.Text = $"共发现 {_lastReport.EmptyFolders.Count} 个空文件夹";
            StatusText.Text = $"扫描完成：共 {_lastReport.TotalFilesScanned} 个文件，总计 {FileEntryItem.FormatBytes(_lastReport.TotalBytesScanned)}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"扫描失败：{ex.Message}";
        }
        finally
        {
            ScanBtn.IsEnabled = true;
        }
    }

    private void OnDeleteDuplicatesClick(object sender, RoutedEventArgs e)
    {
        if (_lastReport == null) return;
        var targets = _lastReport.Duplicates.Where(d => d.IsSelected && File.Exists(d.FullPath)).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show("没有勾选要清理的重复文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var res = System.Windows.MessageBox.Show($"确定将 {targets.Count} 个重复副本移入回收站吗？", "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        int deleted = 0;
        foreach (var item in targets)
        {
            try
            {
                DiskAnalyzerService.MoveToRecycleBin(item.FullPath);
                deleted++;
            }
            catch { }
        }
        StatusText.Text = $"已将 {deleted} 个重复文件移入回收站。";
        OnScanClick(sender, e);
    }

    private void OnDeleteLargeClick(object sender, RoutedEventArgs e)
    {
        if (LargeListView.SelectedItem is not LargeFileItem item) return;
        var res = System.Windows.MessageBox.Show($"确定将「{item.Name}」({item.SizeText}) 移入回收站吗？", "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            DiskAnalyzerService.MoveToRecycleBin(item.FullPath);
            OnScanClick(sender, e);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"删除失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnLargeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LargeListView.SelectedItem is LargeFileItem item && File.Exists(item.FullPath))
            Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"");
    }

    private void OnCleanEmptyFoldersClick(object sender, RoutedEventArgs e)
    {
        if (_lastReport == null || _lastReport.EmptyFolders.Count == 0) return;
        var res = System.Windows.MessageBox.Show($"确定将 {_lastReport.EmptyFolders.Count} 个空文件夹移入回收站吗？", "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        int removed = 0;
        foreach (string dir in _lastReport.EmptyFolders.ToList())
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    DiskAnalyzerService.MoveToRecycleBin(dir);
                    removed++;
                }
            }
            catch { }
        }
        StatusText.Text = $"已清理 {removed} 个空文件夹。";
        OnScanClick(sender, e);
    }

    private void OnPreviewOrganizeClick(object sender, RoutedEventArgs e)
    {
        string dir = DirBox.Text.Trim();
        if (!Directory.Exists(dir)) return;
        try
        {
            _organizePlan = FileOpsService.BuildSmartOrganizePlan(dir);
            OrganizePlanList.ItemsSource = _organizePlan;
            ExecOrganizeBtn.IsEnabled = _organizePlan.Count > 0;
            OrganizeSummaryText.Text = $"预览完成：共 {_organizePlan.Count} 个散落文件将被归类到对应子文件夹（尚未移动任何文件）。";
            StatusText.Text = OrganizeSummaryText.Text;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "安全护栏拦截", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnExecuteOrganizeClick(object sender, RoutedEventArgs e)
    {
        if (_organizePlan.Count == 0) return;
        var res = System.Windows.MessageBox.Show(
            $"确定要按预览方案整理 {_organizePlan.Count} 个文件吗？\n执行后随时可点击「撤销上次整理」还原。",
            "顺压智能整理", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            _organizeUndoStack = FileOpsService.ExecuteOrganizePlan(_organizePlan);
            _organizePlan.Clear();
            OrganizePlanList.ItemsSource = null;
            ExecOrganizeBtn.IsEnabled = false;
            UndoOrganizeBtn.IsEnabled = _organizeUndoStack.Count > 0;
            OrganizeSummaryText.Text = $"✅ 已成功归类整理 {_organizeUndoStack.Count} 个文件！";
            StatusText.Text = OrganizeSummaryText.Text;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"整理失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnUndoOrganizeClick(object sender, RoutedEventArgs e)
    {
        if (_organizeUndoStack.Count == 0) return;
        try
        {
            FileToolsService.UndoBatchRename(_organizeUndoStack);
            int restored = _organizeUndoStack.Count;
            _organizeUndoStack.Clear();
            UndoOrganizeBtn.IsEnabled = false;
            OrganizeSummaryText.Text = $"↩ 已将 {restored} 个文件原路还原回原位置！";
            StatusText.Text = OrganizeSummaryText.Text;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"撤销失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
