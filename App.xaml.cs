using System.IO;
using System.Net;
using System.Windows;
using FlowZip.Services;
using FlowZip.Views;

namespace FlowZip;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Ensure TLS 1.2 is enabled on Windows 7 SP1 / 8.1 for Gitee / GitCode / GitHub update checks
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        base.OnStartup(e);

        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--uninstall", StringComparison.OrdinalIgnoreCase))
        {
            var res = System.Windows.MessageBox.Show(
                "确定要卸载「顺压 FlowZip」的右键菜单、文件关联和快捷方式吗？",
                "卸载顺压 FlowZip", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                InstallerService.Uninstall();
                System.Windows.MessageBox.Show("卸载完成！", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        // Handle right-click context menu quick commands without opening the main window
        if (e.Args.Length >= 2 && TryParseQuickMode(e.Args[0], out var mode))
        {
            string targetPath = e.Args[1];
            if (File.Exists(targetPath) || Directory.Exists(targetPath))
            {
                var quickWin = new QuickTaskWindow(mode, targetPath);
                MainWindow = quickWin;
                quickWin.Show();
                return;
            }
        }

        var mainWindow = new MainWindow(e.Args);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private static bool TryParseQuickMode(string flag, out QuickTaskMode mode)
    {
        switch (flag.ToLowerInvariant())
        {
            case "--smart-extract":
                mode = QuickTaskMode.SmartExtract;
                return true;
            case "--extract-here":
                mode = QuickTaskMode.ExtractHere;
                return true;
            case "--extract-folder":
                mode = QuickTaskMode.ExtractToNamedFolder;
                return true;
            case "--extract-to":
                mode = QuickTaskMode.ExtractToPickedFolder;
                return true;
            case "--compress-zip":
                mode = QuickTaskMode.CompressToZip;
                return true;
            default:
                mode = default;
                return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ArchiveService.CleanupTempCache();
        base.OnExit(e);
    }
}
