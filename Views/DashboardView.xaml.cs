using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class DashboardView : UserControl
{
    private readonly Action<string> _openFile;
    private readonly Action _openBrowser;
    private readonly Action _openConverter;
    private readonly Action _openCleaner;
    private readonly Action _openUtility;
    private readonly Action _openSettings;
    private readonly Action _openLanTransfer;
    private readonly Action _openDiff;
    private readonly Action _openSecurity;

    public DashboardView(
        Action<string> openFile,
        Action openBrowser,
        Action openConverter,
        Action openCleaner,
        Action openUtility,
        Action openSettings,
        Action openLanTransfer,
        Action openDiff,
        Action openSecurity)
    {
        InitializeComponent();
        _openFile = openFile;
        _openBrowser = openBrowser;
        _openConverter = openConverter;
        _openCleaner = openCleaner;
        _openUtility = openUtility;
        _openSettings = openSettings;
        _openLanTransfer = openLanTransfer;
        _openDiff = openDiff;
        _openSecurity = openSecurity;
        ApplyLocalization(LocalizationService.Current);
        LocalizationService.LanguageChanged += ApplyLocalization;
        RefreshRecent();
    }

    private void ApplyLocalization(AppLanguageOption lang)
    {
        HeroAppNameText.Text = lang.AppName;
        HeroSubtitleText.Text = lang.HeroSubtitle;
        DashSettingsBtn.Content = lang.SettingsBtn;
    }

    public void RefreshRecent()
    {
        var items = SettingsService.Current.RecentFiles.Where(File.Exists).ToList();
        RecentListControl.ItemsSource = items;
        EmptyRecentText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenArchiveOrFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择压缩包、图片、视频或文档",
            Filter = "所有支持的文件|*.zip;*.7z;*.rar;*.tar;*.gz;*.cbz;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.mp4;*.mkv;*.avi;*.mp3;*.txt;*.md;*.json|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            _openFile(dlg.FileName);
    }

    private async void OnCreateZipClick(object sender, RoutedEventArgs e)
    {
        var openDlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要打包为 ZIP 的一个或多个文件",
            Multiselect = true
        };
        if (openDlg.ShowDialog() != true || openDlg.FileNames.Length == 0) return;

        string firstDir = Path.GetDirectoryName(openDlg.FileNames[0]) ?? Environment.CurrentDirectory;
        var saveDlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存 ZIP 压缩包",
            InitialDirectory = firstDir,
            FileName = Path.GetFileNameWithoutExtension(openDlg.FileNames[0]) + ".zip",
            Filter = "ZIP 压缩包 (*.zip)|*.zip"
        };
        if (saveDlg.ShowDialog() != true) return;

        try
        {
            await Task.Run(() => ArchiveService.CreateZipFromPaths(openDlg.FileNames, saveDlg.FileName));
            System.Windows.MessageBox.Show($"打包完成：\n{saveDlg.FileName}", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
            _openFile(saveDlg.FileName);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"打包失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenBrowserClick(object sender, RoutedEventArgs e) => _openBrowser();
    private void OnOpenConverterClick(object sender, RoutedEventArgs e) => _openConverter();
    private void OnOpenCleanerClick(object sender, RoutedEventArgs e) => _openCleaner();
    private void OnOpenUtilityClick(object sender, RoutedEventArgs e) => _openUtility();
    private void OnOpenInstallSettingsClick(object sender, RoutedEventArgs e) => _openSettings();
    private void OnOpenLanTransferClick(object sender, RoutedEventArgs e) => _openLanTransfer();
    private void OnOpenDiffClick(object sender, RoutedEventArgs e) => _openDiff();
    private void OnOpenSecurityClick(object sender, RoutedEventArgs e) => _openSecurity();

    private void OnRecentItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string path && File.Exists(path))
            _openFile(path);
    }

    private void OnClearRecentClick(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.RecentFiles.Clear();
        SettingsService.Save();
        RefreshRecent();
    }
}
