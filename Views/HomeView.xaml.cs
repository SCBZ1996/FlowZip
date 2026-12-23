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

public partial class HomeView : UserControl
{
    private readonly Action<string, bool> _openFileCallback;
    private readonly Action<string, List<string>>? _openToolCallback;
    private string _currentDir = string.Empty;
    private readonly Stack<string> _backStack = new();
    private readonly Stack<string> _forwardStack = new();
    private List<FileEntryItem> _allItems = new();
    private FileEntryItem? _selectedItem;

    public event Action<string>? TitleChanged;

    public HomeView(Action<string, bool> openFileCallback, string? initialDir = null, Action<string, List<string>>? openToolCallback = null)
    {
        InitializeComponent();
        _openFileCallback = openFileCallback;
        _openToolCallback = openToolCallback;
        LoadDrives();

        string startDir = !string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)
            ? initialDir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        NavigateTo(startDir);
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

    public void NavigateTo(string dirPath, bool recordHistory = true)
    {
        if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
        if (recordHistory && !string.IsNullOrEmpty(_currentDir) && !string.Equals(_currentDir, dirPath, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Push(_currentDir);
            _forwardStack.Clear();
        }

        try
        {
            var items = new List<FileEntryItem>();
            var di = new DirectoryInfo(dirPath);

            foreach (var sub in di.EnumerateDirectories())
            {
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

            _currentDir = di.FullName;
            PathBox.Text = _currentDir;
            _allItems = items
                .OrderByDescending(i => i.IsDirectory)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            ApplyFilter();
            string tabName = string.IsNullOrEmpty(di.Name) ? di.FullName : di.Name;
            TitleChanged?.Invoke(tabName);
        }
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

    private void OnFileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItem = FileListView.SelectedItem as FileEntryItem;
        UpdatePreviewPane(_selectedItem);
    }

    private void UpdatePreviewPane(FileEntryItem? item)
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
                var bmp = new BitmapImage();
                using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                bmp.BeginInit();
                bmp.DecodePixelWidth = 360;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
                PreviewImage.Source = bmp;
                PreviewImageBorder.Visibility = Visibility.Visible;
                return;
            }
            catch { }
        }
        else if (item.Kind == FileKind.Text)
        {
            try
            {
                using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                int len = (int)Math.Min(fs.Length, 4096);
                byte[] buf = new byte[len];
                int read = fs.Read(buf, 0, len);
                PreviewText.Text = Encoding.UTF8.GetString(buf, 0, read);
                PreviewTextBorder.Visibility = Visibility.Visible;
                return;
            }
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
}
