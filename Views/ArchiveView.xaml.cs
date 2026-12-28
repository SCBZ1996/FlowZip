using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class ArchiveView : UserControl, IDisposable
{
    private readonly string _archivePath;
    private readonly Action<FileEntryItem, List<FileEntryItem>, string?> _onDirectPreview;
    private readonly CancellationTokenSource _tabCts = new();
    private List<FileEntryItem> _allEntries = new();
    private List<FileEntryItem> _currentItems = new();
    private ArchiveStats _stats = new();
    private string _currentVirtualDir = string.Empty;
    private string? _workingPassword;
    private int? _encodingCodePage;

    public void Dispose()
    {
        _tabCts.Cancel();
        _tabCts.Dispose();
    }

    public ArchiveView(string archivePath, Action<FileEntryItem, List<FileEntryItem>, string?> onDirectPreview)
    {
        InitializeComponent();
        _archivePath = archivePath;
        _onDirectPreview = onDirectPreview;
        LoadArchiveAsync();
    }

    private async void LoadArchiveAsync(string? explicitPassword = null)
    {
        StatusLeftText.Text = "正在读取压缩包索引（自动尝试常用密码本）...";
        try
        {
            var result = await Task.Run(() => ArchiveService.ReadArchiveIndex(_archivePath, explicitPassword, _encodingCodePage));
            _allEntries = result.AllEntries;
            _stats = result.Stats;
            _workingPassword = _stats.UsedPassword;
            NavigateTo(string.Empty);
            string encBadge = _stats.IsEncrypted ? "🔑 已解密  |  " : "";
            StatusRightText.Text = $"{encBadge}{_stats.FormatName}  |  {_stats.FileCount} 个文件  |  原始 {FileEntryItem.FormatBytes(_stats.TotalUncompressedSize)}  |  压缩后 {FileEntryItem.FormatBytes(_stats.TotalCompressedSize)} ({_stats.RatioPercent:F0}%)";
        }
        catch (ArchivePasswordRequiredException)
        {
            var dlg = new PasswordPromptDialog(Path.GetFileName(_archivePath)) { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.EnteredPassword))
            {
                if (dlg.SaveToCodebook)
                    SettingsService.AddPassword(dlg.EnteredPassword);
                LoadArchiveAsync(dlg.EnteredPassword);
            }
            else
            {
                StatusLeftText.Text = "已取消输入密码。";
            }
        }
        catch (Exception ex)
        {
            StatusLeftText.Text = $"读取压缩包失败：{ex.Message}";
            System.Windows.MessageBox.Show($"无法打开压缩包：\n{ex.Message}", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void NavigateTo(string virtualDir)
    {
        _currentVirtualDir = virtualDir.Trim('/');
        _currentItems = ArchiveService.GetChildrenAtPath(_allEntries, _currentVirtualDir);
        UpBtn.IsEnabled = !string.IsNullOrEmpty(_currentVirtualDir);
        VirtualPathText.Text = string.IsNullOrEmpty(_currentVirtualDir)
            ? $"🗜️ {Path.GetFileName(_archivePath)} /"
            : $"🗜️ {Path.GetFileName(_archivePath)} / {_currentVirtualDir}";
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string q = FilterBox.Text.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _currentItems
            : _currentItems.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        EntryListView.ItemsSource = filtered;
        StatusLeftText.Text = $"当前目录 {filtered.Count} 项";
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnEncodingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (EncodingCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int cp))
        {
            _encodingCodePage = cp > 0 ? cp : null;
            LoadArchiveAsync(_workingPassword);
        }
    }

    private void OnUpClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentVirtualDir)) return;
        int idx = _currentVirtualDir.LastIndexOf('/');
        NavigateTo(idx >= 0 ? _currentVirtualDir[..idx] : string.Empty);
    }

    private void OnArchivePreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            FilterBox.Focus();
            FilterBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (FilterBox.IsFocused) return;

        if (e.Key == Key.Back)
        {
            OnUpClick(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && EntryListView.SelectedItem is FileEntryItem item)
        {
            if (item.IsDirectory) NavigateTo(item.ArchiveKey);
            else _onDirectPreview(item, _currentItems, _workingPassword);
            e.Handled = true;
        }
    }

    private void OnEntryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryListView.SelectedItem is not FileEntryItem item) return;
        if (item.IsDirectory)
            NavigateTo(item.ArchiveKey);
        else
            _onDirectPreview(item, _currentItems, _workingPassword);
    }

    private void OnPreviewSelectedClick(object sender, RoutedEventArgs e)
    {
        if (EntryListView.SelectedItem is FileEntryItem item && !item.IsDirectory)
            _onDirectPreview(item, _currentItems, _workingPassword);
    }

    private async void OnTestIntegrityClick(object sender, RoutedEventArgs e)
    {
        StatusLeftText.Text = "正在校验压缩包完整性...";
        try
        {
            var (ok, _, msg) = await FlowScheduler.RunDiskIoAsync(() => ArchiveService.TestArchiveIntegrity(_archivePath, _workingPassword, _tabCts.Token), _tabCts.Token);
            StatusLeftText.Text = msg;
            System.Windows.MessageBox.Show(msg, "顺压完整性校验", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Error);
        }
        catch (OperationCanceledException) { }
    }

    private async void OnSmartExtractClick(object sender, RoutedEventArgs e)
    {
        StatusLeftText.Text = "正在智能解压...";
        try
        {
            string dest = await FlowScheduler.RunDiskIoAsync(() => ArchiveService.SmartExtract(_archivePath, ct: _tabCts.Token, password: _workingPassword, encodingCodePage: _encodingCodePage), _tabCts.Token);
            StatusLeftText.Text = $"智能解压完成：{dest}";
            var res = System.Windows.MessageBox.Show($"智能解压完成！\n目标位置：{dest}\n\n是否打开目标文件夹？",
                "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (res == MessageBoxResult.Yes)
                Process.Start("explorer.exe", dest);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusLeftText.Text = "解压失败";
            System.Windows.MessageBox.Show($"解压失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnExtractAllToClick(object sender, RoutedEventArgs e)
    {
        string? dest = PickFolder("选择解压目标文件夹");
        if (string.IsNullOrEmpty(dest)) return;

        StatusLeftText.Text = "正在解压全部文件...";
        try
        {
            await FlowScheduler.RunDiskIoAsync(() => ArchiveService.ExtractAll(_archivePath, dest, ct: _tabCts.Token, password: _workingPassword, encodingCodePage: _encodingCodePage), _tabCts.Token);
            StatusLeftText.Text = $"已解压到：{dest}";
            Process.Start("explorer.exe", dest);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusLeftText.Text = "解压失败";
            System.Windows.MessageBox.Show($"解压失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnExtractSelectedClick(object sender, RoutedEventArgs e)
    {
        var selected = EntryListView.SelectedItems.Cast<FileEntryItem>().ToList();
        if (selected.Count == 0)
        {
            System.Windows.MessageBox.Show("请先选中要解压的文件或文件夹。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string? dest = PickFolder("选择选中项解压目标文件夹");
        if (string.IsNullOrEmpty(dest)) return;

        StatusLeftText.Text = $"正在解压 {selected.Count} 项...";
        try
        {
            var keys = selected.Select(s => s.ArchiveKey).ToList();
            await FlowScheduler.RunDiskIoAsync(() => ArchiveService.ExtractSelected(_archivePath, keys, dest, _workingPassword, _tabCts.Token, _encodingCodePage), _tabCts.Token);
            StatusLeftText.Text = $"已解压 {selected.Count} 项到：{dest}";
            Process.Start("explorer.exe", dest);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusLeftText.Text = "解压失败";
            System.Windows.MessageBox.Show($"解压失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string? PickFolder(string description)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true
        };
        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
    }
}
