using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class LanTransferView : UserControl, IDisposable
{
    private readonly LanTransferService _service = new();

    public LanTransferView(IEnumerable<string>? initialFiles = null)
    {
        InitializeComponent();

        string defaultRoot = Directory.Exists(@"D:\")
            ? @"D:\"
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (initialFiles != null)
        {
            string? first = initialFiles.FirstOrDefault();
            if (!string.IsNullOrEmpty(first))
            {
                if (Directory.Exists(first)) defaultRoot = first;
                else if (File.Exists(first)) defaultRoot = Path.GetDirectoryName(first) ?? defaultRoot;
            }
        }

        _service.SetRootDirectory(defaultRoot);
        RootDirBox.Text = _service.RootDirectory;

        _service.ReadPcClipboard = () => Dispatcher.Invoke(() =>
        {
            try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : string.Empty; }
            catch { return string.Empty; }
        });

        _service.WritePcClipboard = text => Dispatcher.Invoke(() =>
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
                QuickClipBox.Text = text;
            }
            catch { }
        });

        _service.LogReceived += msg => Dispatcher.Invoke(() =>
        {
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            LogBox.ScrollToEnd();
        });

        Loaded += (_, _) => StartServer();
    }

    private void StartServer()
    {
        if (_service.IsRunning) return;
        try
        {
            _service.AllowWrite = AllowWriteCheck.IsChecked == true;
            string url = _service.Start();
            UrlText.Text = url;
            TokenBadgeText.Text = $"🔐 本次安全访问令牌：{_service.AccessToken}";
            QrImage.Source = LanTransferService.GenerateQrBitmap(url);
            ToggleServerBtn.Content = "⏹ 停止跨屏互联";
        }
        catch (Exception ex)
        {
            UrlText.Text = $"启动失败：{ex.Message}";
        }
    }

    private void OnToggleServerClick(object sender, RoutedEventArgs e)
    {
        if (_service.IsRunning)
        {
            _service.Stop();
            QrImage.Source = null;
            UrlText.Text = "服务已停止";
            TokenBadgeText.Text = string.Empty;
            ToggleServerBtn.Content = "🚀 启动跨屏互联";
        }
        else
        {
            StartServer();
        }
    }

    private void OnPickRootDirClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择允许手机端访问的共享根目录",
            UseDescriptionForTitle = true,
            SelectedPath = _service.RootDirectory
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _service.SetRootDirectory(dlg.SelectedPath);
            RootDirBox.Text = _service.RootDirectory;
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] 已切换共享根目录：{_service.RootDirectory}\n");
        }
    }

    private void OnWritePermChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _service.AllowWrite = AllowWriteCheck.IsChecked == true;
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] 权限已切换为：{(_service.AllowWrite ? "可读写" : "只读模式")}\n");
    }

    private void OnCopyUrlClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_service.ActiveUrl))
            System.Windows.Clipboard.SetText(_service.ActiveUrl);
    }

    private void OnOpenRootDirClick(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(_service.RootDirectory))
            Process.Start("explorer.exe", _service.RootDirectory);
    }

    private void OnSetPcClipboardClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(QuickClipBox.Text))
            System.Windows.Clipboard.SetText(QuickClipBox.Text);
    }

    private void OnLanDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnRootBoxDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;

        string targetDir = Directory.Exists(paths[0]) ? paths[0] : (Path.GetDirectoryName(paths[0]) ?? string.Empty);
        if (!string.IsNullOrEmpty(targetDir) && Directory.Exists(targetDir))
        {
            _service.SetRootDirectory(targetDir);
            RootDirBox.Text = _service.RootDirectory;
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] 📂 已拖拽切换共享根目录：{_service.RootDirectory}\n");
            LogBox.ScrollToEnd();
            if (!_service.IsRunning) StartServer();
        }
    }

    private async void OnLanDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        if (paths == null || paths.Length == 0) return;
        e.Handled = true;

        // If a single folder is dropped -> switch shared root directly to that folder
        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            _service.SetRootDirectory(paths[0]);
            RootDirBox.Text = _service.RootDirectory;
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] 📂 已拖拽切换共享根目录：{_service.RootDirectory}\n");
            LogBox.ScrollToEnd();
            if (!_service.IsRunning) StartServer();
            return;
        }

        // Otherwise copy dropped files into current shared root directory for instant phone download
        string destRoot = _service.RootDirectory;
        if (string.IsNullOrEmpty(destRoot) || !Directory.Exists(destRoot)) return;

        int copied = 0;
        await Task.Run(() =>
        {
            foreach (string src in paths)
            {
                try
                {
                    if (File.Exists(src))
                    {
                        string dest = Path.Combine(destRoot, Path.GetFileName(src));
                        if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                        {
                            copied++;
                            continue;
                        }
                        if (File.Exists(dest))
                        {
                            string stem = Path.GetFileNameWithoutExtension(dest);
                            string ext = Path.GetExtension(dest);
                            int n = 1;
                            while (File.Exists(dest)) dest = Path.Combine(destRoot, $"{stem}_{n++}{ext}");
                        }
                        File.Copy(src, dest);
                        copied++;
                    }
                }
                catch { }
            }
        });

        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] 📥 已快捷投放 {copied} 个文件到共享目录（手机端刷新即可下载）\n");
        LogBox.ScrollToEnd();
        if (!_service.IsRunning) StartServer();
    }

    public void Dispose() => _service.Dispose();
}
