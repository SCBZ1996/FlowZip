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
