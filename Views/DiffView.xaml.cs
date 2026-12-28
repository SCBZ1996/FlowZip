using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class DiffView : UserControl
{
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
            DiffTabs.SelectedIndex = 0;
            if (files.Count >= 2)
            {
                LeftFileBox.Text = files[0];
                RightFileBox.Text = files[1];
                OnRunTextDiffClick(sender, e);
            }
            else if (string.IsNullOrWhiteSpace(LeftFileBox.Text) || !File.Exists(LeftFileBox.Text.Trim()))
            {
                LeftFileBox.Text = files[0];
                TextDiffStatus.Text = $"已放入左侧文件：{Path.GetFileName(files[0])}，再拖入第二个文件即自动对比。";
            }
            else
            {
                RightFileBox.Text = files[0];
                OnRunTextDiffClick(sender, e);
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

    private async void OnRunTextDiffClick(object sender, RoutedEventArgs e)
    {
        string l = LeftFileBox.Text.Trim();
        string r = RightFileBox.Text.Trim();
        if (!File.Exists(l) || !File.Exists(r))
        {
            System.Windows.MessageBox.Show("请先选择两个有效文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TextDiffStatus.Text = "正在计算行级差异...";
        try
        {
            int added = 0, removed = 0;
            var lines = await Task.Run(() => DiffService.DiffTextFiles(l, r, out added, out removed));
            TextDiffList.ItemsSource = lines;
            TextDiffStatus.Text = $"对比完成：新增 +{added} 行，删除 -{removed} 行，总计 {lines.Count} 行。";
        }
        catch (Exception ex)
        {
            TextDiffStatus.Text = $"对比失败：{ex.Message}";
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
            System.Windows.MessageBox.Show("请先选择两个有效文件夹。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        FolderDiffStatus.Text = "正在比对双目录文件哈希...";
        try
        {
            var items = await Task.Run(() => DiffService.DiffFolders(l, r));
            FolderDiffList.ItemsSource = items;
            int diffCount = items.Count(i => !i.Status.Contains("一致"));
            FolderDiffStatus.Text = $"扫描完成：共 {items.Count} 个文件，其中 {diffCount} 项存在差异。";
        }
        catch (Exception ex)
        {
            FolderDiffStatus.Text = $"扫描失败：{ex.Message}";
        }
    }
}
