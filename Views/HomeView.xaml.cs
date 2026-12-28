using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class HomeView : UserControl, IDisposable
{
    private readonly Action<string, bool> _openFileCallback;
    private readonly Action<string, List<string>>? _openToolCallback;
    private string _currentDir = string.Empty;
    public string CurrentDirectory => _currentDir;
    private readonly Stack<string> _backStack = new();
    private readonly Stack<string> _forwardStack = new();
    private List<FileEntryItem> _allItems = new();
    private FileEntryItem? _selectedItem;
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _navCts;

    public void Dispose()
    {
        _previewCts?.Cancel(); _previewCts?.Dispose(); _previewCts = null;
        _navCts?.Cancel(); _navCts?.Dispose(); _navCts = null;
    }

    public event Action<string>? TitleChanged;

    public HomeView(Action<string, bool> openFileCallback, string? initialDir = null, Action<string, List<string>>? openToolCallback = null)
    {
        InitializeComponent();
        _openFileCallback = openFileCallback;
        _openToolCallback = openToolCallback;
        LoadDrives();
        LoadTags();

        string startDir = !string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)
            ? initialDir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        NavigateTo(startDir);
        Unloaded += (_, _) => { _previewCts?.Cancel(); _previewCts?.Dispose(); _previewCts = null; };
    }

    private void LoadTags()
    {
        if (TagsPanel == null) return;
        TagsPanel.Children.Clear();
        var tags = SettingsService.Current.FileTags;
        if (tags.Count == 0)
        {
            TagsPanel.Children.Add(new TextBlock
            {
                Text = "右键文件可添加收藏",
                Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                FontSize = 11,
                Margin = new Thickness(8, 2, 0, 2)
            });
            return;
        }

        foreach (var kv in tags.Take(20))
        {
            string path = kv.Key;
            string name = Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name)) name = path;
            var btn = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("GhostButton"),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                Content = $"⭐ {name}",
                ToolTip = path,
                Tag = path
            };
            btn.Click += (s, _) =>
            {
                if (s is System.Windows.Controls.Button b && b.Tag is string p)
                {
                    if (Directory.Exists(p)) NavigateTo(p);
                    else if (File.Exists(p)) _openFileCallback(p, false);
                }
            };
            TagsPanel.Children.Add(btn);
        }
    }

    private void LoadDrives()
    {
        DrivesPanel.Children.Clear();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
        {
            string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "本地磁盘" : drive.VolumeLabel;
            var btn = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("GhostButton"),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                Content = $"💾 {label} ({drive.Name.TrimEnd('\\')})",
                Tag = drive.RootDirectory.FullName
            };
            btn.Click += (s, _) =>
            {
                if (s is System.Windows.Controls.Button b && b.Tag is string path)
                    NavigateTo(path);
            };
            DrivesPanel.Children.Add(btn);
        }
    }

    public async void NavigateTo(string dirPath, bool recordHistory = true)
    {
        if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
        if (recordHistory && !string.IsNullOrEmpty(_currentDir) && !string.Equals(_currentDir, dirPath, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Push(_currentDir);
            _forwardStack.Clear();
        }

        _navCts?.Cancel();
        _navCts?.Dispose();
        var cts = new CancellationTokenSource();
        _navCts = cts;
        var ct = cts.Token;

        StatusText.Text = $"正在读取目录 {dirPath}...";
        try
        {
            var (fullName, dirName, sorted) = await FlowScheduler.RunInteractiveAsync(() =>
            {
                var items = new List<FileEntryItem>();
                var di = new DirectoryInfo(dirPath);

                foreach (var sub in di.EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    if ((sub.Attributes & FileAttributes.System) != 0) continue;
                    items.Add(new FileEntryItem
                    {
                        Name = sub.Name,
                        FullPath = sub.FullName,
                        IsDirectory = true,
                        Kind = FileKind.Folder,
                        ModifiedTime = sub.LastWriteTime
                    });
                }

                foreach (var file in di.EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    if ((file.Attributes & FileAttributes.System) != 0) continue;
                    items.Add(new FileEntryItem
                    {
                        Name = file.Name,
                        FullPath = file.FullName,
                        IsDirectory = false,
                        Kind = FileClassifier.Classify(file.FullName),
                        Size = file.Length,
                        ModifiedTime = file.LastWriteTime
                    });
                }

                var ordered = items
                    .OrderByDescending(i => i.IsDirectory)
                    .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return (di.FullName, di.Name, ordered);
            }, ct);

            if (ct.IsCancellationRequested) return;

            _currentDir = fullName;
            PathBox.Text = _currentDir;
            _allItems = sorted;

            ApplyFilter();
            string tabName = string.IsNullOrEmpty(dirName) ? fullName : dirName;
            TitleChanged?.Invoke(tabName);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusText.Text = $"无法访问目录：{ex.Message}";
        }
    }

    private void ApplyFilter()
    {
        string q = SearchBox.Text.Trim();
        var view = string.IsNullOrEmpty(q)
            ? _allItems
            : _allItems.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        FileListView.ItemsSource = view;
        StatusText.Text = $"共 {view.Count} 项  |  {_currentDir}";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnPathKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            NavigateTo(PathBox.Text.Trim());
    }

    private void OnHomePreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (PathBox.IsFocused || SearchBox.IsFocused) return;

        if (e.Key == Key.Back)
        {
            OnUpClick(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            OnRefreshClick(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && FileListView.SelectedItem is FileEntryItem item)
        {
            OpenItem(item);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && FileListView.SelectedItems.Count > 0)
        {
            var targets = FileListView.SelectedItems.Cast<FileEntryItem>().ToList();
            var confirm = System.Windows.MessageBox.Show(
                $"确定将选中的 {targets.Count} 项移入 Windows 回收站吗？",
                "顺压安全删除", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
            {
                foreach (var t in targets)
                {
                    try { DiskAnalyzerService.MoveToRecycleBin(t.FullPath); } catch { }
                }
                NavigateTo(_currentDir, recordHistory: false);
            }
            e.Handled = true;
        }
    }

    private void OnUpClick(object sender, RoutedEventArgs e)
    {
        var parent = Directory.GetParent(_currentDir);
        if (parent != null)
            NavigateTo(parent.FullName);
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_backStack.Count == 0) return;
        _forwardStack.Push(_currentDir);
        NavigateTo(_backStack.Pop(), recordHistory: false);
    }

    private void OnForwardClick(object sender, RoutedEventArgs e)
    {
        if (_forwardStack.Count == 0) return;
        _backStack.Push(_currentDir);
        NavigateTo(_forwardStack.Pop(), recordHistory: false);
    }

    private void OnNewFolderClick(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(_currentDir)) return;
        string candidate = Path.Combine(_currentDir, "新建文件夹");
        int i = 1;
        while (Directory.Exists(candidate)) candidate = Path.Combine(_currentDir, $"新建文件夹 ({i++})");
        try
        {
            Directory.CreateDirectory(candidate);
            NavigateTo(_currentDir, recordHistory: false);
        }
        catch (Exception ex) { StatusText.Text = $"新建文件夹失败：{ex.Message}"; }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => NavigateTo(_currentDir, recordHistory: false);

    private void OnQuickDesktopClick(object sender, RoutedEventArgs e) =>
        NavigateTo(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));

    private void OnQuickDownloadsClick(object sender, RoutedEventArgs e)
    {
        string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(dl)) NavigateTo(dl);
    }

    private void OnQuickDocumentsClick(object sender, RoutedEventArgs e) =>
        NavigateTo(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    private void OnQuickPicturesClick(object sender, RoutedEventArgs e) =>
        NavigateTo(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));

    private void OnQuickVideosClick(object sender, RoutedEventArgs e) =>
        NavigateTo(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));

    private async void OnFileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItem = FileListView.SelectedItem as FileEntryItem;
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var item = _selectedItem;

        try
        {
            await Task.Delay(120, cts.Token);
            if (!cts.IsCancellationRequested)
                await UpdatePreviewPaneAsync(item, cts.Token);
        }
        catch (OperationCanceledException) { }
    }

    private async Task UpdatePreviewPaneAsync(FileEntryItem? item, CancellationToken ct)
    {
        PreviewEmptyPanel.Visibility = Visibility.Collapsed;
        PreviewImageBorder.Visibility = Visibility.Collapsed;
        PreviewTextBorder.Visibility = Visibility.Collapsed;
        PreviewIconPanel.Visibility = Visibility.Collapsed;
        PreviewMetaPanel.Visibility = Visibility.Collapsed;

        if (item == null)
        {
            PreviewEmptyPanel.Visibility = Visibility.Visible;
            return;
        }

        PreviewMetaPanel.Visibility = Visibility.Visible;
        MetaNameText.Text = item.Name;
        MetaDetailText.Text = $"{item.TypeLabel}  ·  {item.SizeText}\n修改时间：{item.ModifiedText}";
        PreviewOpenBtn.Content = item.IsDirectory ? "打开文件夹" : "在新标签页打开";

        if (item.Kind == FileKind.Image)
        {
            try
            {
                var bmp = await FlowScheduler.RunInteractiveAsync(() =>
                {
                    var b = new BitmapImage();
                    using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    b.BeginInit();
                    b.DecodePixelWidth = 360;
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.StreamSource = fs;
                    b.EndInit();
                    b.Freeze();
                    return b;
                }, ct);
                if (ct.IsCancellationRequested) return;
                PreviewImage.Source = bmp;
                PreviewImageBorder.Visibility = Visibility.Visible;
                return;
            }
            catch (OperationCanceledException) { return; }
            catch { }
        }
        else if (item.Kind == FileKind.Text)
        {
            try
            {
                string snippet = await FlowScheduler.RunInteractiveAsync(() =>
                {
                    using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    int len = (int)Math.Min(fs.Length, 4096);
                    byte[] buf = new byte[len];
                    int read = fs.Read(buf, 0, len);
                    return Encoding.UTF8.GetString(buf, 0, read);
                }, ct);
                if (ct.IsCancellationRequested) return;
                PreviewText.Text = snippet;
                PreviewTextBorder.Visibility = Visibility.Visible;
                return;
            }
            catch (OperationCanceledException) { return; }
            catch { }
        }

        PreviewBigIcon.Text = item.Icon;
        PreviewHintText.Text = item.Kind switch
        {
            FileKind.Archive => "压缩包：双击可免解压直看内部文件",
            FileKind.Video => "视频文件：双击进入播放器",
            FileKind.Audio => "音频文件：双击播放",
            FileKind.Folder => "文件夹：双击进入目录",
            _ => "双击以文本或十六进制查看"
        };
        PreviewIconPanel.Visibility = Visibility.Visible;
    }

    private void OpenItem(FileEntryItem item, bool forceHex = false)
    {
        if (item.IsDirectory)
            NavigateTo(item.FullPath);
        else
            _openFileCallback(item.FullPath, forceHex);
    }

    private void OnFileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FileListView.SelectedItem is FileEntryItem item)
            OpenItem(item);
    }

    private void OnPreviewOpenClick(object sender, RoutedEventArgs e)
    {
        if (_selectedItem != null)
            OpenItem(_selectedItem);
    }

    private void OnOpenFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要打开的压缩包、图片、视频或文件",
            Filter = "所有支持的文件|*.zip;*.7z;*.rar;*.tar;*.gz;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.mp4;*.mkv;*.avi;*.mov;*.mp3;*.wav;*.txt;*.md;*.json;*.xml;*.cs;*.py|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            _openFileCallback(dlg.FileName, false);
    }

    private async void OnCreateZipClick(object sender, RoutedEventArgs e)
    {
        var selected = FileListView.SelectedItems.Cast<FileEntryItem>().ToList();
        if (selected.Count == 0)
        {
            System.Windows.MessageBox.Show("请先在文件列表中选中要打包的文件或文件夹。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string defaultName = selected.Count == 1
            ? Path.GetFileNameWithoutExtension(selected[0].Name)
            : "顺压归档";

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "打包为 ZIP 压缩包",
            InitialDirectory = _currentDir,
            FileName = $"{defaultName}.zip",
            Filter = "ZIP 压缩包 (*.zip)|*.zip"
        };

        if (dlg.ShowDialog() != true) return;

        StatusText.Text = "正在打包 ZIP...";
        try
        {
            var paths = selected.Select(s => s.FullPath).ToList();
            await Task.Run(() => ArchiveService.CreateZipFromPaths(paths, dlg.FileName));
            NavigateTo(_currentDir);
            StatusText.Text = $"打包完成：{Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"打包失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnContextOpenClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is FileEntryItem item)
            OpenItem(item);
    }

    private void OnContextOpenHexClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is FileEntryItem item && !item.IsDirectory)
            OpenItem(item, forceHex: true);
    }

    private async void OnContextSmartExtractClick(object sender, RoutedEventArgs e)
    {
        var archives = FileListView.SelectedItems.Cast<FileEntryItem>()
            .Where(i => i.Kind == FileKind.Archive)
            .ToList();

        if (archives.Count == 0)
        {
            System.Windows.MessageBox.Show("请至少选中一个压缩包文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StatusText.Text = $"正在批量智能解压 {archives.Count} 个压缩包...";
        try
        {
            await Task.Run(() =>
            {
                foreach (var arc in archives)
                    ArchiveService.SmartExtract(arc.FullPath);
            });
            NavigateTo(_currentDir);
            StatusText.Text = $"批量智能解压完成（共 {archives.Count} 个压缩包）！";
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"解压失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private List<string> GetSelectedPaths() =>
        FileListView.SelectedItems.Cast<FileEntryItem>().Select(i => i.FullPath).ToList();

    private void OnContextConvertClick(object sender, RoutedEventArgs e) => _openToolCallback?.Invoke("convert", GetSelectedPaths());
    private void OnContextHashClick(object sender, RoutedEventArgs e) => _openToolCallback?.Invoke("hash", GetSelectedPaths());
    private void OnContextUnlockClick(object sender, RoutedEventArgs e) => _openToolCallback?.Invoke("unlock", GetSelectedPaths());
    private void OnContextRenameClick(object sender, RoutedEventArgs e) => _openToolCallback?.Invoke("rename", GetSelectedPaths());

    private void OnContextRevealClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is FileEntryItem item)
            Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"");
    }

    private void OnContextCopyPathClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is FileEntryItem item)
            System.Windows.Clipboard.SetText(item.FullPath);
    }

    private void OnContextMagicFixClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is not FileEntryItem item || item.IsDirectory) return;
        try
        {
            var detected = FileOpsService.DetectRealFileType(item.FullPath);
            if (detected == null)
            {
                System.Windows.MessageBox.Show("未能通过文件头魔数识别出常见二进制格式（可能是纯文本或未知格式）。", "顺压魔数检测", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string currentExt = Path.GetExtension(item.FullPath);
            if (string.Equals(currentExt, detected.Value.DetectedExt, StringComparison.OrdinalIgnoreCase))
            {
                System.Windows.MessageBox.Show($"✅ 文件头校验正常：{detected.Value.Description} ({detected.Value.DetectedExt})", "顺压魔数检测", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var res = System.Windows.MessageBox.Show(
                $"检测到真实格式为：{detected.Value.Description} ({detected.Value.DetectedExt})\n当前后缀为：{(string.IsNullOrEmpty(currentExt) ? "(无)" : currentExt)}\n\n是否自动修复扩展名？",
                "顺压魔数修复", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                string fixedPath = Path.ChangeExtension(item.FullPath, detected.Value.DetectedExt);
                if (File.Exists(fixedPath))
                    fixedPath = Path.Combine(Path.GetDirectoryName(item.FullPath)!, $"{Path.GetFileNameWithoutExtension(item.FullPath)}_fixed{detected.Value.DetectedExt}");
                File.Move(item.FullPath, fixedPath);
                NavigateTo(_currentDir, recordHistory: false);
                StatusText.Text = $"✅ 已修复真实后缀：{Path.GetFileName(fixedPath)}";
            }
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"检测失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnContextFlattenFolderClick(object sender, RoutedEventArgs e)
    {
        string targetDir = (FileListView.SelectedItem is FileEntryItem item && item.IsDirectory) ? item.FullPath : _currentDir;
        if (!Directory.Exists(targetDir)) return;
        var res = System.Windows.MessageBox.Show(
            $"确定要将「{targetDir}」下所有子目录中的文件平铺提取到该目录并清理空子目录吗？",
            "平铺提取确认", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            int moved = await Task.Run(() => FileOpsService.FlattenFolder(targetDir));
            NavigateTo(_currentDir, recordHistory: false);
            StatusText.Text = $"✅ 已平铺提取 {moved} 个子目录文件。";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "安全拦截 / 失败", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnContextExportTreeClick(object sender, RoutedEventArgs e)
    {
        string targetDir = (FileListView.SelectedItem is FileEntryItem item && item.IsDirectory) ? item.FullPath : _currentDir;
        if (!Directory.Exists(targetDir)) return;
        try
        {
            string md = await Task.Run(() => FileOpsService.ExportDirectoryTreeMarkdown(targetDir));
            System.Windows.Clipboard.SetText(md);
            string outFile = Path.Combine(targetDir, "目录树_FlowZip.md");
            File.WriteAllText(outFile, md, Encoding.UTF8);
            NavigateTo(_currentDir, recordHistory: false);
            StatusText.Text = $"✅ 目录树已复制到剪贴板并导出为：{Path.GetFileName(outFile)}";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"导出目录树失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnContextRepackZipClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is not FileEntryItem item || item.Kind != FileKind.Archive)
        {
            System.Windows.MessageBox.Show("请先选中一个压缩包文件（如 RAR / 7z / TAR）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outZip = Path.Combine(Path.GetDirectoryName(item.FullPath) ?? _currentDir, $"{Path.GetFileNameWithoutExtension(item.FullPath)}_repack.zip");
        StatusText.Text = $"正在将 {item.Name} 重压为通用 ZIP...";
        try
        {
            await Task.Run(() => FileOpsService.RepackArchiveToZip(item.FullPath, outZip));
            NavigateTo(_currentDir, recordHistory: false);
            StatusText.Text = $"✅ 已重压为标准 ZIP：{Path.GetFileName(outZip)}";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"重压失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnContextToggleTagClick(object sender, RoutedEventArgs e)
    {
        if (FileListView.SelectedItem is not FileEntryItem item) return;
        var tags = SettingsService.Current.FileTags;
        if (tags.ContainsKey(item.FullPath))
        {
            tags.Remove(item.FullPath);
            StatusText.Text = $"已取消收藏：{item.Name}";
        }
        else
        {
            tags[item.FullPath] = "收藏";
            StatusText.Text = $"⭐ 已收藏至左侧标签栏：{item.Name}";
        }
        SettingsService.Save();
        LoadTags();
    }
}
