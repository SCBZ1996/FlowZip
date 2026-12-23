using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class LanTransferView : UserControl, IDisposable
{
    private readonly LanTransferService _service = new();
    private readonly ObservableCollection<string> _files = new();
    private readonly string _receiveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "FlowZip_Receive");

    public LanTransferView(IEnumerable<string>? initialFiles = null)
    {
        InitializeComponent();
        SharedListBox.ItemsSource = _files;
        _service.SetReceiveDirectory(_receiveDir);
        _service.LogReceived += msg => Dispatcher.Invoke(() =>
        {
            LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            LogBox.ScrollToEnd();
        });

        if (initialFiles != null)
        {
            foreach (string f in initialFiles.Where(File.Exists))
                _files.Add(f);
            _service.SetSharedFiles(_files);
        }

        Loaded += (_, _) => StartServer();
    }

    private void StartServer()
    {
        if (_service.IsRunning) return;
        try
        {
            _service.SetSharedFiles(_files);
            string url = _service.Start();
            UrlText.Text = url;
            QrImage.Source = LanTransferService.GenerateQrBitmap(url);
            ToggleServerBtn.Content = "⏹ 停止快传服务";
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
            ToggleServerBtn.Content = "🚀 启动扫码快传";
        }
        else
        {
            StartServer();
        }
    }

    private void OnAddFilesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要传给手机的文件", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (string f in dlg.FileNames)
            if (!_files.Contains(f)) _files.Add(f);
        _service.SetSharedFiles(_files);
    }

    private void OnClearFilesClick(object sender, RoutedEventArgs e)
    {
        _files.Clear();
        _service.SetSharedFiles(_files);
    }

    private void OnFilesDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
        {
            foreach (string p in paths.Where(File.Exists))
                if (!_files.Contains(p)) _files.Add(p);
            _service.SetSharedFiles(_files);
        }
    }

    private void OnOpenReceiveDirClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_receiveDir);
        Process.Start("explorer.exe", _receiveDir);
    }

    public void Dispose() => _service.Dispose();
}
