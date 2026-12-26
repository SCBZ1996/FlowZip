using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class SettingsInstallView : UserControl
{
    private readonly Action _onContextMenuChanged;
    private UpdateCheckResult? _lastUpdateResult;

    public SettingsInstallView(Action onContextMenuChanged)
    {
        InitializeComponent();
        _onContextMenuChanged = onContextMenuChanged;

        var s = SettingsService.Current;
        VersionInfoText.Text = $"当前版本：v{UpdateService.GetCurrentVersionString()}  ·  三源并发：Gitee / GitCode / GitHub";
        AutoCheckUpdateBox.IsChecked = s.AutoCheckUpdates;

        var langChoices = LocalizationService.GetSelectableChoices();
        string selCode = LocalizationService.GetSelectedCode();
        LanguageComboBox.ItemsSource = langChoices;
        LanguageComboBox.SelectedItem = langChoices.FirstOrDefault(c => string.Equals(c.Code, selCode, StringComparison.OrdinalIgnoreCase)) ?? langChoices[0];

        SkinComboBox.ItemsSource = ThemeService.Skins;
        SkinComboBox.SelectedItem = ThemeService.GetById(s.SelectedSkinId);
        AutoHolidaySkinCheck.IsChecked = s.AutoHolidaySkin;

        CtxMasterCheck.IsChecked = s.ContextMenuEnabled;
        CtxArchiveCheck.IsChecked = s.ContextMenuArchives;
        CtxImageCheck.IsChecked = s.ContextMenuImages;
        CtxMediaCheck.IsChecked = s.ContextMenuMedia;
        CtxGeneralCheck.IsChecked = s.ContextMenuGeneral;
        CtxSubOptionsPanel.IsEnabled = s.ContextMenuEnabled;
        RefreshCtxRegStatusBtn();

        InstallDirBox.Text = new InstallOptions().InstallDirectory;
        DeleteAfterExtractCheck.IsChecked = s.DeleteArchiveAfterExtract;
        FfmpegPathBox.Text = s.FfmpegPath;
        RefreshPasswords();
    }

    private void RefreshPasswords()
    {
        var s = SettingsService.Current;
        PasswordListBox.ItemsSource = null;
        PasswordListBox.ItemsSource = s.SavedPasswords.ToList();
        if (PasswordBookSummaryText != null)
            PasswordBookSummaryText.Text = $"个人私密库：{s.SavedPasswords.Count} 条  ·  在线社区库：{s.CommunityPasswords.Count} 条  ·  自定义订阅源：{s.CustomPasswordUrls.Count} 个（3 秒熔断保护）";
    }

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || LanguageComboBox.SelectedItem is not LanguageChoiceItem choice) return;
        LocalizationService.SetLanguageByCode(choice.Code);
    }

    private void OnSkinSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || SkinComboBox.SelectedItem is not HolidaySkin skin) return;
        SettingsService.Current.SelectedSkinId = skin.Id;
        SettingsService.Current.AutoHolidaySkin = false;
        AutoHolidaySkinCheck.IsChecked = false;
        SettingsService.Save();
        ThemeService.ApplySkin(skin);
    }

    private void OnAutoHolidaySkinChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        SettingsService.Current.AutoHolidaySkin = AutoHolidaySkinCheck.IsChecked == true;
        SettingsService.Save();
        ThemeService.ApplySkin(ThemeService.ResolveActiveSkin());
    }

    // ==================== Update Checker ====================
    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        CheckUpdateBtn.IsEnabled = false;
        DownloadUpdateBtn.Visibility = Visibility.Collapsed;
        LanzouUpdateBtn.Visibility = Visibility.Collapsed;
        UpdateStatusText.Text = "正在并发检测 Gitee / GitCode / GitHub 最新版本...";

        _lastUpdateResult = await UpdateService.CheckForUpdateAsync();
        UpdateStatusText.Text = _lastUpdateResult.Message;
        if (_lastUpdateResult.HasUpdate)
        {
            var prompt = new UpdatePromptWindow(_lastUpdateResult) { Owner = Window.GetWindow(this) };
            prompt.ShowDialog();
            if (prompt.ShouldExitApplication)
                System.Windows.Application.Current.Shutdown();
        }
        CheckUpdateBtn.IsEnabled = true;
    }

    private void OnOpenLanzouClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastUpdateResult?.LanzouUrl))
            Process.Start(new ProcessStartInfo(_lastUpdateResult.LanzouUrl) { UseShellExecute = true });
    }

    private async void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_lastUpdateResult == null) return;
        if (string.IsNullOrEmpty(_lastUpdateResult.SetupDownloadUrl) || string.IsNullOrEmpty(_lastUpdateResult.SetupFileName))
        {
            Process.Start(new ProcessStartInfo(_lastUpdateResult.ReleasePageUrl) { UseShellExecute = true });
            return;
        }

        DownloadUpdateBtn.IsEnabled = false;
        var prog = new Progress<int>(p => UpdateStatusText.Text = $"正在下载新版安装程序... {p}%");
        try
        {
            await UpdateService.DownloadAndLaunchInstallerAsync(_lastUpdateResult.SetupDownloadUrl, _lastUpdateResult.SetupFileName, prog);
            UpdateStatusText.Text = "新版安装程序已启动，即将完成升级！";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"下载失败：{ex.Message}";
            DownloadUpdateBtn.IsEnabled = true;
        }
    }

    // ==================== Granular Context Menu Toggles ====================
    private void RefreshCtxRegStatusBtn()
    {
        if (ToggleRegCtxBtn == null) return;
        bool win11 = Win11SparsePackageService.IsInstalled();
        bool classic = FlowZip.Services.ContextMenuService.IsRegistered();
        ToggleRegCtxBtn.Content = win11
            ? LocalizationService.T("✅ Win11 右键已启用")
            : (classic ? LocalizationService.T("✅ 右键已注册") : LocalizationService.T("🖱️ 注册右键"));
    }

    private void OnToggleRegisterContextMenuClick(object sender, RoutedEventArgs e)
    {
        bool win11 = Win11SparsePackageService.IsInstalled();
        bool classic = FlowZip.Services.ContextMenuService.IsRegistered();
        try
        {
            if (win11 || classic)
            {
                var confirm = System.Windows.MessageBox.Show("确定要从 Windows 右键菜单中移除「顺压 FlowZip」吗？", "顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
                if (win11) Win11SparsePackageService.Uninstall();
                if (classic) FlowZip.Services.ContextMenuService.Unregister();
            }
            else if (Win11SparsePackageService.IsWindows11 && Win11SparsePackageService.HasMsixPackage)
            {
                FlowZip.Services.ContextMenuService.Unregister();
                Win11SparsePackageService.Install();
            }
            else
            {
                FlowZip.Services.ContextMenuService.Register();
            }
            RefreshCtxRegStatusBtn();
            _onContextMenuChanged();
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"操作失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnCtxMasterChanged(object sender, RoutedEventArgs e)
    {
        if (CtxSubOptionsPanel != null)
            CtxSubOptionsPanel.IsEnabled = CtxMasterCheck.IsChecked == true;
    }

    private void OnApplyContextMenuSettingsClick(object sender, RoutedEventArgs e)
    {
        var s = SettingsService.Current;
        s.ContextMenuEnabled = CtxMasterCheck.IsChecked == true;
        s.ContextMenuArchives = CtxArchiveCheck.IsChecked == true;
        s.ContextMenuImages = CtxImageCheck.IsChecked == true;
        s.ContextMenuMedia = CtxMediaCheck.IsChecked == true;
        s.ContextMenuGeneral = CtxGeneralCheck.IsChecked == true;
        SettingsService.Save(); // Also syncs HKCU\Software\FlowZip\ContextMenu for C++ Win11 extension

        try
        {
            if (!s.ContextMenuEnabled)
            {
                FlowZip.Services.ContextMenuService.Unregister();
            }
            else if (!Win11SparsePackageService.IsInstalled())
            {
                FlowZip.Services.ContextMenuService.Register();
            }
            _onContextMenuChanged();
            System.Windows.MessageBox.Show(
                s.ContextMenuEnabled
                    ? "✅ 右键菜单分项设置已立即生效！"
                    : "✅ 已关闭全部顺压鼠标右键菜单。",
                "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"应用右键设置失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnRegisterDefaultAppsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string exe = Environment.ProcessPath ?? string.Empty;
            InstallerService.RegisterSystemDefaultHandlers(
                exe,
                archives: DefArchiveCheck.IsChecked == true,
                images: DefImageCheck.IsChecked == true,
                videos: DefVideoCheck.IsChecked == true,
                audio: DefAudioCheck.IsChecked == true);
            InstallerService.OpenWindowsDefaultAppsSettings();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"注册默认程序失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenDefaultAppsPageClick(object sender, RoutedEventArgs e) =>
        InstallerService.OpenWindowsDefaultAppsSettings();

    // ==================== Installer & Codebook ====================
    private void OnPickInstallDirClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择顺压 FlowZip 安装目录",
            UseDescriptionForTitle = true,
            SelectedPath = InstallDirBox.Text
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            InstallDirBox.Text = dlg.SelectedPath;
    }

    private void OnInstallNowClick(object sender, RoutedEventArgs e)
    {
        var opts = new InstallOptions
        {
            InstallDirectory = InstallDirBox.Text.Trim(),
            CreateDesktopShortcut = DesktopShortcutCheck.IsChecked == true,
            CreateStartMenuShortcut = StartMenuCheck.IsChecked == true,
            RegisterContextMenu = ContextMenuCheck.IsChecked == true,
            AssociateArchives = AssociateCheck.IsChecked == true
        };

        try
        {
            string exe = InstallerService.Install(opts);
            _onContextMenuChanged();
            var res = System.Windows.MessageBox.Show(
                $"🎉 顺压 FlowZip 安装成功！\n\n安装位置：{opts.InstallDirectory}\n\n是否打开安装目录？",
                "顺压 FlowZip 安装完成", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (res == MessageBoxResult.Yes)
                Process.Start("explorer.exe", $"/select,\"{exe}\"");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"安装失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnUninstallClick(object sender, RoutedEventArgs e)
    {
        var res = System.Windows.MessageBox.Show(
            "确定要移除顺压 FlowZip 的桌面/开始菜单快捷方式、右键菜单与文件关联吗？",
            "卸载确认", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            InstallerService.Uninstall();
            _onContextMenuChanged();
            System.Windows.MessageBox.Show("已彻底清理所有系统集成与快捷方式。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"卸载失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnAddPasswordClick(object sender, RoutedEventArgs e)
    {
        string pwd = NewPasswordBox.Text.Trim();
        if (string.IsNullOrEmpty(pwd)) return;
        SettingsService.AddPassword(pwd);
        NewPasswordBox.Clear();
        RefreshPasswords();
    }

    private void OnRemovePasswordClick(object sender, RoutedEventArgs e)
    {
        if (PasswordListBox.SelectedItem is string pwd)
        {
            SettingsService.RemovePassword(pwd);
            RefreshPasswords();
        }
    }

    private async void OnSyncPasswordBookClick(object sender, RoutedEventArgs e)
    {
        SyncPwdBookBtn.IsEnabled = false;
        PwdSyncStatusText.Text = "正在并发拉取 Gitee / GitCode / GitHub 社区密码本...";
        try
        {
            var res = await PasswordBookService.UpdateFromOnlineAsync();
            PwdSyncStatusText.Text = res.Message;
            RefreshPasswords();
        }
        catch (Exception ex) { PwdSyncStatusText.Text = $"同步失败：{ex.Message}"; }
        finally { SyncPwdBookBtn.IsEnabled = true; }
    }

    private void OnAddCustomPwdUrlClick(object sender, RoutedEventArgs e)
    {
        string url = CustomPwdUrlBox.Text.Trim();
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            System.Windows.MessageBox.Show("请输入有效的 http(s):// 密码本 Raw 订阅地址。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!SettingsService.Current.CustomPasswordUrls.Contains(url))
        {
            SettingsService.Current.CustomPasswordUrls.Add(url);
            SettingsService.Save();
        }
        CustomPwdUrlBox.Clear();
        PwdSyncStatusText.Text = $"✅ 已添加订阅源：{url}（点击「三源在线更新密码本」即可拉取）";
        RefreshPasswords();
    }

    private void OnImportPasswordsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "导入密码本 (.txt)", Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            int added = PasswordBookService.ImportFromFile(dlg.FileName);
            RefreshPasswords();
            PwdSyncStatusText.Text = $"✅ 导入完成：新增 {added} 条个人密码。";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"导入失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnExportPasswordsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = "导出密码本 (.txt)", FileName = "FlowZip_passwords.txt", Filter = "文本文件 (*.txt)|*.txt" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            PasswordBookService.ExportToFile(dlg.FileName);
            PwdSyncStatusText.Text = $"✅ 已导出全部密码至：{dlg.FileName}";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnPrefsChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        SettingsService.Current.DeleteArchiveAfterExtract = DeleteAfterExtractCheck.IsChecked == true;
        SettingsService.Current.AutoCheckUpdates = AutoCheckUpdateBox.IsChecked == true;
        SettingsService.Save();
    }

    private void OnPickFfmpegClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 ffmpeg.exe",
            Filter = "FFmpeg (ffmpeg.exe)|ffmpeg.exe|所有程序 (*.exe)|*.exe"
        };
        if (dlg.ShowDialog() == true)
        {
            FfmpegPathBox.Text = dlg.FileName;
            SettingsService.Current.FfmpegPath = dlg.FileName;
            SettingsService.Save();
        }
    }

    private void OnSaveFfmpegClick(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.FfmpegPath = FfmpegPathBox.Text.Trim();
        SettingsService.Save();
        System.Windows.MessageBox.Show("FFmpeg 路径已保存。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string BuildDiagText() =>
        $"FlowZip: v{UpdateService.GetCurrentVersionString()}\nOS: {Environment.OSVersion}\nCores: {Environment.ProcessorCount}\nLang: {LocalizationService.Current.Code}\nWin11Menu: {Win11SparsePackageService.IsInstalled()}\nFFmpeg: {SettingsService.ResolveFfmpegPath() ?? "None"}";

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(BuildDiagText());
        System.Windows.MessageBox.Show("📋 系统诊断信息已复制到剪贴板。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        string logDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip", "logs");
        System.IO.Directory.CreateDirectory(logDir);
        Process.Start("explorer.exe", logDir);
    }

    private void OnOpenGithubFeedbackClick(object sender, RoutedEventArgs e)
    {
        string url = $"https://github.com/SCBZ1996/FlowZip/issues/new?title={Uri.EscapeDataString("[Feedback] FlowZip 意见反馈")}&body={Uri.EscapeDataString(BuildDiagText())}";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnOpenGiteeFeedbackClick(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(BuildDiagText());
        Process.Start(new ProcessStartInfo("https://gitee.com/zhuocang/flowzip-releases/issues/new") { UseShellExecute = true });
    }
}
