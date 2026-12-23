using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class UpdatePromptWindow : Window
{
    private readonly UpdateCheckResult _info;
    public bool ShouldExitApplication { get; private set; }

    public UpdatePromptWindow(UpdateCheckResult info)
    {
        InitializeComponent();
        _info = info;

        VersionJumpText.Text = $"v{info.CurrentVersion}  →  v{info.LatestVersion}";
        NotesBox.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? "• 性能优化与体验升级\n• 点击下方按钮立即获取最新版本"
            : info.ReleaseNotes;

        if (info.IsMandatory)
        {
            HeaderTitleText.Text = "🚨 顺压大版本强制更新";
            PolicyBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(225, 29, 72));
            PolicyBadgeText.Text = "大版本 · 强制更新";
            SourceAndReasonText.Text = $"来源：{info.SourceName} · {info.MandatoryReason}";

            // Hide skip/ignore controls for mandatory update
            CloseXBtn.Visibility = Visibility.Collapsed;
            IgnoreBtn.Visibility = Visibility.Collapsed;
            LaterBtn.Visibility = Visibility.Collapsed;
            ExitAppBtn.Visibility = Visibility.Visible;
        }
        else
        {
            HeaderTitleText.Text = "✨ 发现顺压新版本";
            PolicyBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235));
            PolicyBadgeText.Text = "小版本 · 可选更新";
            SourceAndReasonText.Text = $"来源：{info.SourceName} · 推荐更新以获得最新功能与修复";
        }

        if (string.IsNullOrEmpty(info.LanzouUrl))
            LanzouBtn.Visibility = Visibility.Collapsed;
    }

    private async void OnUpdateNowClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_info.SetupDownloadUrl) || string.IsNullOrEmpty(_info.SetupFileName))
        {
            Process.Start(new ProcessStartInfo(_info.ReleasePageUrl) { UseShellExecute = true });
            return;
        }

        UpdateNowBtn.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;

        var prog = new Progress<int>(p =>
        {
            DownloadBar.Value = p;
            ProgressPctText.Text = $"{p}%";
            ProgressStatusText.Text = $"正在下载 {_info.SetupFileName}...";
        });

        try
        {
            await UpdateService.DownloadAndLaunchInstallerAsync(_info.SetupDownloadUrl, _info.SetupFileName, prog);
            ProgressStatusText.Text = "✅ 下载完成，正在启动新版安装程序...";
            ShouldExitApplication = true;
            await Task.Delay(500);
            Close();
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = $"下载失败：{ex.Message}（可尝试点击「蓝奏云下载」）";
            UpdateNowBtn.IsEnabled = true;
        }
    }

    private void OnLanzouClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_info.LanzouUrl))
            Process.Start(new ProcessStartInfo(_info.LanzouUrl) { UseShellExecute = true });
    }

    private void OnIgnoreClick(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.IgnoredUpdateVersion = _info.LatestVersion;
        SettingsService.Save();
        Close();
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        if (_info.IsMandatory) return;
        Close();
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e)
    {
        ShouldExitApplication = true;
        Close();
    }
}
