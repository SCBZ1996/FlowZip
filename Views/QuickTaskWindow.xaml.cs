using System.IO;
using System.Windows;
using FlowZip.Services;

namespace FlowZip.Views;

public enum QuickTaskMode
{
    SmartExtract,
    ExtractHere,
    ExtractToNamedFolder,
    ExtractToPickedFolder,
    CompressToZip
}

public partial class QuickTaskWindow : Window
{
    private readonly QuickTaskMode _mode;
    private readonly string _targetPath;
    private readonly CancellationTokenSource _cts = new();

    public QuickTaskWindow(QuickTaskMode mode, string targetPath)
    {
        InitializeComponent();
        _mode = mode;
        _targetPath = targetPath;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        string fileName = Path.GetFileName(_targetPath.TrimEnd('\\', '/'));
        TargetHintText.Text = fileName;

        string? pickedDest = null;
        if (_mode == QuickTaskMode.ExtractToPickedFolder)
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = $"选择「{fileName}」的解压目标文件夹",
                UseDescriptionForTitle = true,
                SelectedPath = Path.GetDirectoryName(_targetPath) ?? string.Empty
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            {
                Close();
                return;
            }
            pickedDest = dlg.SelectedPath;
        }

        TaskTitleText.Text = _mode switch
        {
            QuickTaskMode.SmartExtract => "⚡ 顺压 · 智能解压",
            QuickTaskMode.ExtractHere => "📂 顺压 · 解压到当前文件夹",
            QuickTaskMode.ExtractToNamedFolder => "📁 顺压 · 解压到同名文件夹",
            QuickTaskMode.ExtractToPickedFolder => "🎯 顺压 · 解压到指定位置",
            QuickTaskMode.CompressToZip => "🗜️ 顺压 · 快速压缩为 ZIP",
            _ => "顺压正在处理..."
        };

        var progress = new Progress<TaskProgressInfo>(info =>
        {
            TaskProgressBar.Value = info.Percent;
            PercentText.Text = $"{info.Percent}%";
            if (!string.IsNullOrEmpty(info.CurrentItem))
                CurrentFileText.Text = info.CurrentItem;
        });

        try
        {
            await ExecuteTaskAsync(pickedDest, progress, explicitPassword: null);
            TaskProgressBar.Value = 100;
            PercentText.Text = "100%";
            CurrentFileText.Text = "处理完成！";
            await Task.Delay(350);
            Close();
        }
        catch (ArchivePasswordRequiredException)
        {
            var dlg = new PasswordPromptDialog(fileName) { Owner = this };
            if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.EnteredPassword))
            {
                if (dlg.SaveToCodebook) SettingsService.AddPassword(dlg.EnteredPassword);
                try
                {
                    await ExecuteTaskAsync(pickedDest, progress, dlg.EnteredPassword);
                    TaskProgressBar.Value = 100;
                    PercentText.Text = "100%";
                    CurrentFileText.Text = "解密并处理完成！";
                    await Task.Delay(350);
                }
                catch (Exception ex2)
                {
                    System.Windows.MessageBox.Show($"密码错误或解压失败：\n{ex2.Message}", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            Close();
        }
        catch (OperationCanceledException)
        {
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"操作失败：\n{ex.Message}", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private Task ExecuteTaskAsync(string? pickedDest, IProgress<TaskProgressInfo> progress, string? explicitPassword)
    {
        return Task.Run(() =>
        {
            switch (_mode)
            {
                case QuickTaskMode.SmartExtract:
                    ArchiveService.SmartExtract(_targetPath, null, progress, _cts.Token, explicitPassword);
                    break;

                case QuickTaskMode.ExtractHere:
                    string here = Path.GetDirectoryName(_targetPath) ?? Environment.CurrentDirectory;
                    ArchiveService.ExtractAll(_targetPath, here, progress, _cts.Token, explicitPassword);
                    break;

                case QuickTaskMode.ExtractToNamedFolder:
                    ArchiveService.ExtractToNamedFolder(_targetPath, progress, _cts.Token, explicitPassword);
                    break;

                case QuickTaskMode.ExtractToPickedFolder:
                    ArchiveService.ExtractAll(_targetPath, pickedDest!, progress, _cts.Token, explicitPassword);
                    break;

                case QuickTaskMode.CompressToZip:
                    string parent = Path.GetDirectoryName(_targetPath.TrimEnd('\\', '/')) ?? Environment.CurrentDirectory;
                    string baseName = Directory.Exists(_targetPath)
                        ? new DirectoryInfo(_targetPath).Name
                        : Path.GetFileNameWithoutExtension(_targetPath);
                    string outZip = GetUniqueZipPath(parent, baseName);
                    ArchiveService.CreateZipFromPaths(new[] { _targetPath }, outZip, progress, _cts.Token);
                    break;
            }
        });
    }

    private static string GetUniqueZipPath(string dir, string baseName)
    {
        string candidate = Path.Combine(dir, $"{baseName}.zip");
        int idx = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{baseName} ({idx++}).zip");
        }
        return candidate;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        CancelBtn.IsEnabled = false;
        CurrentFileText.Text = "正在取消...";
        _cts.Cancel();
    }
}
