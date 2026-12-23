using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class SecurityView : UserControl
{
    private readonly ObservableCollection<string> _shredFiles = new();

    public SecurityView(string? initialVaultFile = null)
    {
        InitializeComponent();
        ShredListBox.ItemsSource = _shredFiles;
        if (!string.IsNullOrEmpty(initialVaultFile) && File.Exists(initialVaultFile))
            VaultFileBox.Text = initialVaultFile;
    }

    private void OnPickVaultFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要加密或解密 (.fze) 的文件" };
        if (dlg.ShowDialog() == true) VaultFileBox.Text = dlg.FileName;
    }

    private void OnVaultFileDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0 && File.Exists(paths[0]))
        {
            VaultFileBox.Text = paths[0];
        }
    }

    private async void OnEncryptClick(object sender, RoutedEventArgs e)
    {
        string path = VaultFileBox.Text.Trim();
        string pwd = VaultPwdBox.Password;
        if (!File.Exists(path) || string.IsNullOrEmpty(pwd))
        {
            System.Windows.MessageBox.Show("请选择文件并输入加密密码。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        VaultStatusText.Text = "正在进行 AES-256-GCM 加密...";
        try
        {
            string outPath = await Task.Run(() => SecurityFileService.EncryptFile(path, pwd));
            VaultStatusText.Text = $"✅ 加密完成：{outPath}";
            Process.Start("explorer.exe", $"/select,\"{outPath}\"");
        }
        catch (Exception ex)
        {
            VaultStatusText.Text = $"❌ 加密失败：{ex.Message}";
        }
    }

    private async void OnDecryptClick(object sender, RoutedEventArgs e)
    {
        string path = VaultFileBox.Text.Trim();
        string pwd = VaultPwdBox.Password;
        if (!File.Exists(path) || string.IsNullOrEmpty(pwd))
        {
            System.Windows.MessageBox.Show("请选择 .fze 文件并输入密码。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        VaultStatusText.Text = "正在校验并解密...";
        try
        {
            string outPath = await Task.Run(() => SecurityFileService.DecryptFile(path, pwd));
            VaultStatusText.Text = $"✅ 解密还原成功：{outPath}";
            Process.Start("explorer.exe", $"/select,\"{outPath}\"");
        }
        catch (Exception ex)
        {
            VaultStatusText.Text = $"❌ {ex.Message}";
        }
    }

    private void OnAddShredClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要彻底粉碎的文件", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (string f in dlg.FileNames)
            if (!_shredFiles.Contains(f)) _shredFiles.Add(f);
    }

    private void OnClearShredClick(object sender, RoutedEventArgs e) => _shredFiles.Clear();

    private void OnShredDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
        {
            foreach (string p in paths.Where(File.Exists))
                if (!_shredFiles.Contains(p)) _shredFiles.Add(p);
        }
    }

    private async void OnRunShredClick(object sender, RoutedEventArgs e)
    {
        if (_shredFiles.Count == 0) return;
        var confirm = System.Windows.MessageBox.Show(
            $"⚠️ 危险确认：即将永久安全粉碎 {_shredFiles.Count} 个文件！\n\n粉碎后文件将无法通过回收站或任何恢复工具找回，确定继续吗？",
            "顺压文件粉碎机", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var targets = _shredFiles.ToList();
        ShredStatusText.Text = "正在进行 3 轮安全覆写粉碎...";
        int count = 0;
        await Task.Run(() =>
        {
            foreach (string f in targets)
            {
                try { SecurityFileService.ShredFile(f, 3); count++; } catch { }
            }
        });
        _shredFiles.Clear();
        ShredStatusText.Text = $"🔥 已永久安全粉碎 {count} 个文件。";
    }
}
