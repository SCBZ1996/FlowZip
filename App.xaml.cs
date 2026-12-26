using System.IO;
using System.Net;
using System.Windows;
using FlowZip.Services;
using FlowZip.Views;

namespace FlowZip;

public partial class App : System.Windows.Application
{
    private SingleInstanceService? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Ensure TLS 1.2 is enabled on Windows 7 SP1 / 8.1 for Gitee / GitCode / GitHub update checks
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        // 3-layer global crash guard so a corrupt file/codec never silently kills FlowZip
        DispatcherUnhandledException += (_, exArgs) =>
        {
            FlowScheduler.LogCrash("Dispatcher", exArgs.Exception);
            exArgs.Handled = true;
            try
            {
                System.Windows.MessageBox.Show(
                    $"操作遇到异常但已被安全拦截，软件不会闪退：\n{exArgs.Exception.Message}\n\n详细日志已保存至 %LocalAppData%\\FlowZip\\logs\\crash.log",
                    "顺压 FlowZip 安全容错", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
            FlowScheduler.LogCrash("AppDomain", exArgs.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, exArgs) =>
        {
            FlowScheduler.LogCrash("UnobservedTask", exArgs.Exception);
            exArgs.SetObserved();
        };

        base.OnStartup(e);
        LocalizationService.RegisterGlobalHooks();
        _ = Task.Run(() => ArchiveService.PruneTempCache());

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

        // Optional CLI smoke-test modes to preview Optional vs Mandatory update dialogs directly
        if (e.Args.Length >= 1 && (e.Args[0] == "--test-update-optional" || e.Args[0] == "--test-update-mandatory"))
        {
            bool mandatory = e.Args[0] == "--test-update-mandatory";
            var cur = new Version(UpdateService.GetCurrentVersionString());
            var latest = mandatory ? new Version(cur.Major + 1, 0, 0) : new Version(cur.Major, cur.Minor, cur.Build + 1);
            string notes = mandatory
                ? "### 顺压 v1.0.0 重大架构升级\n- 全新内核与跨平台同步引擎\n- 蓝奏云：https://wwaqu.lanzoub.com/b0j20f6pi (提取码 c1ue)"
                : "### 顺压小版本体验优化\n- 修复视频播放器字幕同步细节\n- 蓝奏云：https://wwaqu.lanzoub.com/b0j20f6pi (提取码 c1ue)";
            UpdateService.EvaluateUpdatePolicy(cur, latest, notes, out bool hasUpd, out bool isMand, out string reason);
            var sim = new UpdateCheckResult
            {
                HasUpdate = hasUpd,
                IsMandatory = isMand,
                MandatoryReason = reason,
                SourceName = "GitHub / Gitee 演练模拟源",
                CurrentVersion = cur.ToString(),
                LatestVersion = latest.ToString(),
                ReleaseNotes = notes,
                ReleasePageUrl = UpdateService.GitHubRepoUrl + "/releases",
                LanzouUrl = UpdateService.DefaultLanzouUrl
            };
            var win = new UpdatePromptWindow(sim);
            MainWindow = win;
            win.Show();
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

        // Single-instance check for main window (quick context-menu tasks above run independently in parallel)
        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquirePrimary())
        {
            SingleInstanceService.ForwardArgsToPrimary(e.Args.Length > 0 ? e.Args : new[] { "--activate" });
            Shutdown();
            return;
        }

        var mainWindow = new MainWindow(e.Args);
        MainWindow = mainWindow;
        mainWindow.Show();

        _singleInstance.StartListening(incomingArgs =>
        {
            Dispatcher.Invoke(() => mainWindow.HandleExternalArgs(incomingArgs));
        });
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
        SettingsService.FlushPendingSave();
        _singleInstance?.Dispose();
        ArchiveService.PruneTempCache();
        base.OnExit(e);
    }
}
