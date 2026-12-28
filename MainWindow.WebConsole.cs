using System.IO;
using System.Text.Json;
using System.Windows;
using FlowZip.Models;
using FlowZip.Services;
using FlowZip.Views;

namespace FlowZip;

public partial class MainWindow
{
    private WebConsoleHost? _webConsoleHost;
    private WorkspaceTab? _homeTab;

    private System.Windows.Controls.UserControl CreateHomeTabContent()
    {
        _dashboardView ??= new DashboardView(
            openFile: path => OpenFile(path),
            openBrowser: () => OpenNewBrowserTab(canClose: true),
            openConverter: () => OpenConverterTab(),
            openCleaner: () => OpenCleanerTab(),
            openUtility: () => OpenUtilityTab(0),
            openSettings: () => OpenSettingsTab(),
            openLanTransfer: () => OpenLanTransferTab(),
            openDiff: () => OpenDiffTab(),
            openSecurity: () => OpenSecurityTab());

        if (!SettingsService.Current.UseModernWebConsole)
            return _dashboardView;

        return EnsureWebConsoleHost();
    }

    private WebConsoleHost EnsureWebConsoleHost()
    {
        if (_webConsoleHost != null && !_webConsoleHost.IsFailedPermanently)
            return _webConsoleHost;

        var host = new WebConsoleHost();
        host.SetBackdropColor(ThemeService.ResolveActiveSkin().BgStart);
        host.SetZoomPercent(SettingsService.Current.ConsoleZoomPercent);
        host.ConsoleReady += () => Dispatcher.Invoke(() => PushWebConsoleState());
        host.ActionReceived += (action, payload) => Dispatcher.Invoke(() => HandleWebConsoleAction(action, payload));
        host.FileDropped += path => Dispatcher.Invoke(() =>
        {
            if (File.Exists(path)) OpenFile(path);
            else if (Directory.Exists(path)) OpenNewBrowserTab(path, canClose: true);
        });
        host.FallbackRequested += () => Dispatcher.Invoke(() =>
        {
            SettingsService.Current.UseModernWebConsole = false;
            SettingsService.Save();
            SwitchHomeTabSurface(useModern: false);
        });
        _webConsoleHost = host;
        return host;
    }

    private void OnToggleConsoleModeClick(object sender, RoutedEventArgs e)
    {
        bool next = !SettingsService.Current.UseModernWebConsole;
        SettingsService.Current.UseModernWebConsole = next;
        SettingsService.Save();
        SwitchHomeTabSurface(next);
    }

    private void SwitchHomeTabSurface(bool useModern)
    {
        if (_homeTab == null) return;
        System.Windows.Controls.UserControl targetContent = useModern ? EnsureWebConsoleHost() : _dashboardView!;
        _homeTab.Content = targetContent;
        if (_activeTab == _homeTab)
            TabContentHost.Content = targetContent;

        if (!useModern)
            _webConsoleHost?.SetActive(false);
        else
        {
            _webConsoleHost?.SetActive(_activeTab == _homeTab && WindowState != WindowState.Minimized);
            PushWebConsoleState();
        }
        UpdateConsoleModeButton();
    }

    private void UpdateConsoleModeButton()
    {
        if (ConsoleModeBtn == null) return;
        bool modern = SettingsService.Current.UseModernWebConsole && (_webConsoleHost == null || !_webConsoleHost.IsFailedPermanently);
        ConsoleModeBtn.Content = modern ? "旧版" : "新版";
        ConsoleModeBtn.ToolTip = modern
            ? "当前：液态玻璃现代主控台 · 点击切回经典视图 (Ctrl+Shift+U)"
            : "当前：经典原生视图 · 点击切换液态玻璃现代主控台 (Ctrl+Shift+U)";
    }

    private void SyncWebConsoleActivity()
    {
        if (_webConsoleHost == null) return;
        bool isHomeVisible = _activeTab == _homeTab &&
                             ReferenceEquals(_homeTab?.Content, _webConsoleHost) &&
                             WindowState != WindowState.Minimized;
        _webConsoleHost.SetActive(isHomeVisible);
    }

    private long _webStatePushVersion;
    private List<object> _cachedDrives = new();
    private DateTime _drivesCacheAtUtc = DateTime.MinValue;
    private int _driveRefreshInFlight;
    private string? _cachedFfmpegStatus;

    private void PushWebConsoleState(string? toast = null, bool forceDriveRefresh = false)
    {
        if (_webConsoleHost == null || _webConsoleHost.IsFailedPermanently) return;

        long myVer = Interlocked.Increment(ref _webStatePushVersion);
        var s = SettingsService.Current;
        var activeSkin = ThemeService.ResolveActiveSkin();
        var lang = LocalizationService.Current;
        var recentSnapshot = s.RecentFiles.Take(20).ToList();
        var savedPwds = s.SavedPasswords.Take(24).ToList();

        bool needDriveProbe = forceDriveRefresh || _cachedDrives.Count == 0 || (DateTime.UtcNow - _drivesCacheAtUtc).TotalSeconds > 10;

        if (!needDriveProbe)
        {
            PostConsoleStatePayload(s, activeSkin, lang, recentSnapshot, savedPwds, _cachedDrives, _cachedFfmpegStatus ?? "未检测到（可手动指定）", toast);
            return;
        }

        // Coalesce rapid clicks (e.g., user clicking Drive Refresh 50x rapidly) off the UI thread so UI NEVER blocks!
        if (Interlocked.CompareExchange(ref _driveRefreshInFlight, 1, 0) != 0)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                var drives = BuildDriveSnapshots();
                var validRecent = recentSnapshot.Where(File.Exists).Take(10).ToList();
                string ffStatus = SettingsService.ResolveFfmpegPath() is string fp && !string.IsNullOrEmpty(fp) ? fp : "未检测到（可手动指定）";

                _cachedDrives = drives;
                _drivesCacheAtUtc = DateTime.UtcNow;
                _cachedFfmpegStatus = ffStatus;

                if (Volatile.Read(ref _webStatePushVersion) != myVer && !forceDriveRefresh)
                    return;

                Dispatcher.BeginInvoke(() =>
                {
                    if (_webConsoleHost == null || _webConsoleHost.IsFailedPermanently) return;
                    PostConsoleStatePayload(s, activeSkin, lang, validRecent, savedPwds, drives, ffStatus, toast);
                });
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _driveRefreshInFlight, 0);
            }
        });
    }

    private void PostConsoleStatePayload(
        AppSettings s,
        HolidaySkin activeSkin,
        AppLanguageOption lang,
        List<string> recentFiles,
        List<string> savedPasswords,
        List<object> drives,
        string ffmpegStatus,
        string? toast)
    {
        if (_webConsoleHost == null || _webConsoleHost.IsFailedPermanently) return;

        var payload = new
        {
            version = UpdateService.GetCurrentVersionString(),
            appName = lang.AppName,
            colorMode = s.ConsoleColorMode,
            consoleZoom = s.ConsoleZoomPercent,
            heroSubtitle = LocalizationService.T("Windows 全能文件与媒体终端 — 拖入任意压缩包、图片、视频或文件夹即可秒开"),
            recentTitle = LocalizationService.T("🕒 最近打开"),
            clearRecentLabel = LocalizationService.T("清空记录"),
            openFileLabel = LocalizationService.T("📂 打开文件"),
            createZipLabel = LocalizationService.T("🗜️ 打包为 ZIP"),
            emptyRecentText = LocalizationService.T("暂无最近打开记录 — 可直接将文件或压缩包拖入窗口任意位置。"),
            activeSkin = new
            {
                id = activeSkin.Id,
                badgeText = activeSkin.BadgeText,
                category = activeSkin.Category,
                decorKind = activeSkin.DecorKind,
                bgStart = activeSkin.BgStart,
                glow1 = activeSkin.Glow1,
                glow2 = activeSkin.Glow2,
                glow3 = activeSkin.Glow3,
                accentPrimary = activeSkin.AccentPrimary,
                accentSecondary = activeSkin.AccentSecondary
            },
            autoHolidaySkin = s.AutoHolidaySkin,
            showSkinDecor = s.ShowSkinDecorations,
            restoreLastTabs = s.RestoreLastTabs,
            skins = ThemeService.Skins.Select(sk => new { id = sk.Id, name = sk.DisplayName, category = sk.Category, decorKind = sk.DecorKind, glow1 = sk.Glow1, glow2 = sk.Glow2 }).ToList(),
            selectedLangCode = LocalizationService.GetSelectedCode(),
            languages = LocalizationService.GetSelectableChoices().Select(c => new { code = c.Code, name = c.DisplayName }).ToList(),
            recentFiles,
            drives,
            personalPwdCount = s.SavedPasswords.Count,
            communityPwdCount = s.CommunityPasswords.Count,
            customFeedCount = s.CustomPasswordUrls.Count,
            savedPasswords,
            deleteAfterExtract = s.DeleteArchiveAfterExtract,
            ffmpegStatus,
            ui = new
            {
                settingsBtn = LocalizationService.T("⚙️ 设置"),
                navHome = lang.HomeTab,
                navAppear = LocalizationService.T("🎨 节日液态玻璃皮肤（覆盖主流国家与国际节日）").Split('（')[0].Replace("🎨 ", ""),
                navSystem = LocalizationService.T("🔑 智能解压密码本（剪贴板嗅探 · 命中排序 · 在线三源更新）").Split('（')[0].Replace("🔑 ", ""),
                navEngine = LocalizationService.T("🔍 立即检查更新").Replace("🔍 ", ""),
                drivesTitle = $"💾 {LocalizationService.T("本机磁盘")}",
                langTitle = LocalizationService.T("🌐 界面语言 (Language)"),
                skinTitle = LocalizationService.T("🎨 节日液态玻璃皮肤（覆盖主流国家与国际节日）"),
                pwdTitle = LocalizationService.T("🔑 智能解压密码本（剪贴板嗅探 · 命中排序 · 在线三源更新）")
            },
            ctxEnabled = s.ContextMenuEnabled,
            ctxArchives = s.ContextMenuArchives,
            ctxImages = s.ContextMenuImages,
            ctxMedia = s.ContextMenuMedia,
            ctxGeneral = s.ContextMenuGeneral,
            ctxRegLabel = Win11SparsePackageService.IsInstalled()
                ? LocalizationService.T("✅ Win11 右键已启用")
                : (FlowZip.Services.ContextMenuService.IsRegistered() ? LocalizationService.T("✅ 右键已注册") : LocalizationService.T("🖱️ 注册右键")),
            autoCheckUpdates = s.AutoCheckUpdates,
            ffmpegThreads = FlowScheduler.RecommendedFfmpegThreads,
            toast,
            cards = new[]
            {
                new { id = "openFile",  icon = "📂", title = LocalizationService.T("打开压缩包 / 文件"),   desc = LocalizationService.T("免解压直看图包/视频/表格/文档，智能解压") },
                new { id = "createZip", icon = "🗜️", title = LocalizationService.T("新建压缩包 (ZIP)"),    desc = LocalizationService.T("多文件一键极速打包归档，支持 RAR/7z 重压") },
                new { id = "browser",   icon = "🗂️", title = LocalizationService.T("本地文件浏览"),        desc = LocalizationService.T("右侧实时预览 · 魔数修复后缀 · 收藏标签") },
                new { id = "converter", icon = "🔄", title = LocalizationService.T("格式工坊 & PDF 工具"), desc = LocalizationService.T("指定 KB 压缩/拼图/裁白边 · PDF 水印加密 · 音视频") },
                new { id = "lan",       icon = "📱", title = LocalizationService.T("手机扫码局域网快传"),   desc = LocalizationService.T("手机免装 App，扫码满速双向互传与管理文件") },
                new { id = "diff",      icon = "⚖️", title = LocalizationService.T("文本 & 文件夹对比"),   desc = LocalizationService.T("高亮行级代码差异 + 双目录哈希差异扫描") },
                new { id = "security",  icon = "🔐", title = LocalizationService.T("加密箱 & 文件粉碎机"), desc = LocalizationService.T("1MB 流式 AES-256-GCM 加密 + 防恢复粉碎") },
                new { id = "cleaner",   icon = "🧹", title = LocalizationService.T("重复清理 & 智能整理"), desc = LocalizationService.T("极速查重、大文件透视、一键智能归类（可撤销）") },
                new { id = "utility",   icon = "🛠️", title = LocalizationService.T("哈希 · 解锁 · 改名 · 切分"), desc = LocalizationService.T("MD5/SHA256 校验、解除占用、批量改名、大文件切分") }
            }
        };

        _webConsoleHost.PostStateJson(JsonSerializer.Serialize(payload));
    }

    private async void HandleWebConsoleAction(string action, JsonElement payload)
    {
        switch (action)
        {
            case "openFile":
                OpenFileViaDialog();
                break;
            case "createZip":
                await CreateZipViaDialogAsync();
                break;
            case "openPath":
                if (payload.TryGetProperty("path", out var p) && p.GetString() is string path && File.Exists(path))
                    OpenFile(path);
                break;
            case "clearRecent":
                SettingsService.Current.RecentFiles.Clear();
                SettingsService.Save();
                _dashboardView?.RefreshRecent();
                PushWebConsoleState("✅ 已清空最近打开记录");
                break;
            case "refreshDrives":
                PushWebConsoleState("↻ 已刷新本机磁盘容量", forceDriveRefresh: true);
                break;
            case "openDrive":
                if (payload.TryGetProperty("path", out var dp) && dp.GetString() is string drivePath && Directory.Exists(drivePath))
                    OpenNewBrowserTab(drivePath, canClose: true);
                break;
            case "cleanDrive":
                if (payload.TryGetProperty("path", out var cdp) && cdp.GetString() is string cleanPath && Directory.Exists(cleanPath))
                    OpenCleanerTab(cleanPath);
                break;
            case "openSettings":
                OpenSettingsTab();
                break;
            case "openTool":
                string tool = payload.TryGetProperty("tool", out var t) ? (t.GetString() ?? "") : "";
                switch (tool)
                {
                    case "openFile": OpenFileViaDialog(); break;
                    case "createZip": await CreateZipViaDialogAsync(); break;
                    case "browser": OpenNewBrowserTab(canClose: true); break;
                    case "converter": OpenConverterTab(); break;
                    case "lan": OpenLanTransferTab(); break;
                    case "diff": OpenDiffTab(); break;
                    case "security": OpenSecurityTab(); break;
                    case "cleaner": OpenCleanerTab(); break;
                    case "utility": OpenUtilityTab(0); break;
                }
                break;
            case "setColorMode":
                string mode = payload.TryGetProperty("mode", out var m) ? (m.GetString() ?? "dark") : "dark";
                SettingsService.Current.ConsoleColorMode = mode == "light" ? "light" : "dark";
                SettingsService.Save();
                PushWebConsoleState(mode == "light" ? "☀️ 已切换浅色磨砂模式" : "🌙 已切换深色液态玻璃模式");
                break;
            case "setConsoleZoom":
                int zoomPct = payload.TryGetProperty("percent", out var zp) ? zp.GetInt32() : 100;
                zoomPct = Math.Clamp(zoomPct, 90, 125);
                SettingsService.Current.ConsoleZoomPercent = zoomPct;
                SettingsService.Save();
                _webConsoleHost?.SetZoomPercent(zoomPct);
                PushWebConsoleState($"🔍 控制台缩放已调整为 {zoomPct}%");
                break;
            case "resetWindowSize":
                ResetWindowSizeToDefault(persist: true);
                PushWebConsoleState("📐 已重置主窗口至默认尺寸 (1240×790)");
                break;
            case "setRestoreLastTabs":
                SettingsService.Current.RestoreLastTabs = payload.TryGetProperty("enabled", out var rlt) && rlt.GetBoolean();
                PersistOpenTabsSession(immediate: true);
                PushWebConsoleState(SettingsService.Current.RestoreLastTabs ? "✅ 已开启：下次启动自动恢复上次打开的页签" : "已关闭上次页签记忆");
                break;
            case "setSkin":
                string skinId = payload.TryGetProperty("id", out var sid) ? (sid.GetString() ?? "default") : "default";
                var skin = ThemeService.GetById(skinId);
                SettingsService.Current.SelectedSkinId = skin.Id;
                SettingsService.Current.AutoHolidaySkin = false;
                SettingsService.Save();
                ThemeService.ApplySkin(skin);
                PushWebConsoleState($"🎨 已切换皮肤：{skin.DisplayName}");
                break;
            case "setAutoHoliday":
                SettingsService.Current.AutoHolidaySkin = payload.TryGetProperty("enabled", out var ah) && ah.GetBoolean();
                SettingsService.Save();
                ThemeService.ApplySkin(ThemeService.ResolveActiveSkin());
                PushWebConsoleState("✅ 节日与节气自动换肤设置已更新");
                break;
            case "setSkinDecor":
                SettingsService.Current.ShowSkinDecorations = payload.TryGetProperty("enabled", out var sd) && sd.GetBoolean();
                SettingsService.Save();
                PushWebConsoleState(SettingsService.Current.ShowSkinDecorations ? "✨ 已开启节日氛围装饰元素" : "已切换为纯净无装饰模式");
                break;
            case "setLanguage":
                string code = payload.TryGetProperty("code", out var lc) ? (lc.GetString() ?? "auto") : "auto";
                LocalizationService.SetLanguageByCode(code);
                PushWebConsoleState($"🌐 语言已切换：{LocalizationService.Current.DisplayName}");
                break;
            case "syncPasswordBook":
                var res = await PasswordBookService.UpdateFromOnlineAsync();
                PushWebConsoleState(res.Message);
                break;
            case "addPassword":
                if (payload.TryGetProperty("password", out var pw) && !string.IsNullOrWhiteSpace(pw.GetString()))
                {
                    SettingsService.AddPassword(pw.GetString()!.Trim());
                    PushWebConsoleState("🔑 已添加个人解压密码");
                }
                break;
            case "removePassword":
                if (payload.TryGetProperty("password", out var rpw) && !string.IsNullOrWhiteSpace(rpw.GetString()))
                {
                    SettingsService.RemovePassword(rpw.GetString()!);
                    PushWebConsoleState("🗑 已删除个人密码");
                }
                break;
            case "addCustomPwdUrl":
                if (payload.TryGetProperty("url", out var urlProp) && urlProp.GetString() is string feedUrl && feedUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    if (!SettingsService.Current.CustomPasswordUrls.Contains(feedUrl))
                    {
                        SettingsService.Current.CustomPasswordUrls.Add(feedUrl);
                        SettingsService.Save();
                    }
                    PushWebConsoleState("✅ 已添加自定义订阅源（点击同步即可拉取）");
                }
                else PushWebConsoleState("⚠️ 请输入有效的 http(s):// 密码本地址");
                break;
            case "importPasswords":
                var impDlg = new Microsoft.Win32.OpenFileDialog { Title = "导入密码本 (.txt)", Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*" };
                if (impDlg.ShowDialog() == true)
                {
                    int added = PasswordBookService.ImportFromFile(impDlg.FileName);
                    PushWebConsoleState($"✅ 导入完成：新增 {added} 条个人密码");
                }
                break;
            case "exportPasswords":
                var expDlg = new Microsoft.Win32.SaveFileDialog { Title = "导出密码本 (.txt)", FileName = "FlowZip_passwords.txt", Filter = "文本文件 (*.txt)|*.txt" };
                if (expDlg.ShowDialog() == true)
                {
                    PasswordBookService.ExportToFile(expDlg.FileName);
                    PushWebConsoleState("✅ 已导出全部密码本");
                }
                break;
            case "setDeleteAfterExtract":
                SettingsService.Current.DeleteArchiveAfterExtract = payload.TryGetProperty("enabled", out var dae) && dae.GetBoolean();
                SettingsService.Save();
                PushWebConsoleState("✅ 解压偏好已保存");
                break;
            case "pickFfmpeg":
                var ffDlg = new Microsoft.Win32.OpenFileDialog { Title = "选择 ffmpeg.exe", Filter = "FFmpeg (ffmpeg.exe)|ffmpeg.exe|所有程序 (*.exe)|*.exe" };
                if (ffDlg.ShowDialog() == true)
                {
                    SettingsService.Current.FfmpegPath = ffDlg.FileName;
                    SettingsService.Save();
                    PushWebConsoleState("✅ FFmpeg 路径已保存");
                }
                break;
            case "applyContextMenu":
                var s = SettingsService.Current;
                s.ContextMenuEnabled = payload.TryGetProperty("enabled", out var ce) && ce.GetBoolean();
                s.ContextMenuArchives = payload.TryGetProperty("archives", out var ca) && ca.GetBoolean();
                s.ContextMenuImages = payload.TryGetProperty("images", out var ci) && ci.GetBoolean();
                s.ContextMenuMedia = payload.TryGetProperty("media", out var cm) && cm.GetBoolean();
                s.ContextMenuGeneral = payload.TryGetProperty("general", out var cg) && cg.GetBoolean();
                SettingsService.Save();
                try
                {
                    if (!s.ContextMenuEnabled) FlowZip.Services.ContextMenuService.Unregister();
                    else if (!Win11SparsePackageService.IsInstalled()) FlowZip.Services.ContextMenuService.Register();
                    RefreshContextMenuButton();
                    PushWebConsoleState("✅ 右键菜单设置已立即生效");
                }
                catch (Exception ex) { PushWebConsoleState($"右键设置失败：{ex.Message}"); }
                break;
            case "toggleContextMenuReg":
                ToggleSystemContextMenuRegistration();
                break;
            case "openDefaultApps":
                try
                {
                    string exe = Environment.ProcessPath ?? string.Empty;
                    InstallerService.RegisterSystemDefaultHandlers(exe, archives: true, images: true, videos: true, audio: true);
                }
                catch { }
                InstallerService.OpenWindowsDefaultAppsSettings();
                break;
            case "checkUpdates":
                PushWebConsoleState("🔍 正在三源并发检查更新...");
                var upd = await UpdateService.CheckForUpdateAsync();
                PushWebConsoleState(upd.Message);
                if (upd.HasUpdate)
                {
                    var prompt = new UpdatePromptWindow(upd) { Owner = this };
                    prompt.ShowDialog();
                    if (prompt.ShouldExitApplication) System.Windows.Application.Current.Shutdown();
                }
                break;
            case "setAutoUpdate":
                SettingsService.Current.AutoCheckUpdates = payload.TryGetProperty("enabled", out var au) && au.GetBoolean();
                SettingsService.Save();
                PushWebConsoleState("✅ 自动更新检查设置已保存");
                break;
            case "copyDiagnostics":
                string diag = BuildDiagnosticsSummary();
                System.Windows.Clipboard.SetText(diag);
                PushWebConsoleState("📋 系统诊断信息已复制到剪贴板");
                break;
            case "openLogsFolder":
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip", "logs");
                Directory.CreateDirectory(logDir);
                System.Diagnostics.Process.Start("explorer.exe", logDir);
                break;
            case "submitFeedback":
                string ch = payload.TryGetProperty("channel", out var chp) ? (chp.GetString() ?? "github") : "github";
                string ftype = payload.TryGetProperty("type", out var ftp) ? (ftp.GetString() ?? "bug") : "bug";
                string ftitle = payload.TryGetProperty("title", out var ftip) ? (ftip.GetString() ?? "") : "";
                string fbody = payload.TryGetProperty("body", out var fbp) ? (fbp.GetString() ?? "") : "";
                string prefix = ftype switch { "feature" => "[Feature] ", "ui" => "[UI] ", _ => "[Bug] " };
                string fullTitle = string.IsNullOrWhiteSpace(ftitle) ? $"{prefix}FlowZip 反馈" : $"{prefix}{ftitle}";
                string fullBody = $"{(string.IsNullOrWhiteSpace(fbody) ? "（请补充详细描述）" : fbody)}\n\n---\n{BuildDiagnosticsSummary()}";
                string targetUrl = ch == "gitee"
                    ? "https://gitee.com/zhuocang/flowzip-releases/issues/new"
                    : $"https://github.com/SCBZ1996/FlowZip/issues/new?title={Uri.EscapeDataString(fullTitle)}&body={Uri.EscapeDataString(fullBody)}";
                if (ch == "gitee") System.Windows.Clipboard.SetText($"{fullTitle}\n\n{fullBody}");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(targetUrl) { UseShellExecute = true });
                PushWebConsoleState(ch == "gitee" ? "🇨🇳 已打开 Gitee 反馈页（反馈正文已复制到剪贴板）" : "🚀 已打开 GitHub Issues 提交页");
                break;
        }
    }

    private static string BuildDiagnosticsSummary()
    {
        return $"FlowZip Version: v{UpdateService.GetCurrentVersionString()}\n" +
               $"OS: {Environment.OSVersion}\n" +
               $"64-Bit OS: {Environment.Is64BitOperatingSystem} | CPU Cores: {Environment.ProcessorCount}\n" +
               $"Language: {LocalizationService.Current.Code} ({LocalizationService.GetSelectedCode()})\n" +
               $"Win11 Sparse Menu: {Win11SparsePackageService.IsInstalled()}\n" +
               $"FFmpeg: {SettingsService.ResolveFfmpegPath() ?? "Not configured"}";
    }

    private static List<object> BuildDriveSnapshots()
    {
        var list = new List<object>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                long total = Math.Max(1, d.TotalSize);
                long free = Math.Max(0, d.AvailableFreeSpace);
                long used = Math.Max(0, total - free);
                double pct = (double)used * 100.0 / total;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "本地磁盘" : d.VolumeLabel;
                list.Add(new
                {
                    letter = d.Name.TrimEnd('\\'),
                    root = d.RootDirectory.FullName,
                    label,
                    format = d.DriveFormat,
                    usedText = FileEntryItem.FormatBytes(used),
                    totalText = FileEntryItem.FormatBytes(total),
                    freeText = FileEntryItem.FormatBytes(free),
                    usedPercent = Math.Round(pct, 1)
                });
            }
            catch { }
        }
        return list;
    }

    private void OpenFileViaDialog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择压缩包、图片、视频或文档",
            Filter = "所有支持的文件|*.zip;*.7z;*.rar;*.tar;*.gz;*.jpg;*.jpeg;*.png;*.webp;*.gif;*.mp4;*.mkv;*.avi;*.mp3;*.txt;*.md;*.json;*.csv;*.xlsx;*.docx;*.pdf|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            OpenFile(dlg.FileName);
    }

    private async Task CreateZipViaDialogAsync()
    {
        var openDlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要打包为 ZIP 的多个文件", Multiselect = true };
        if (openDlg.ShowDialog() != true || openDlg.FileNames.Length == 0) return;

        var saveDlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存新建 ZIP 压缩包",
            InitialDirectory = Path.GetDirectoryName(openDlg.FileNames[0]) ?? Environment.CurrentDirectory,
            FileName = "顺压新建归档.zip",
            Filter = "ZIP 压缩包 (*.zip)|*.zip"
        };
        if (saveDlg.ShowDialog() != true) return;

        string? zipPwd = null;
        var askEnc = System.Windows.MessageBox.Show(
            "是否为此新建 ZIP 设置 AES-256 加密密码？\n\n选择「是」设置密码加密，选择「否」直接普通打包。",
            "顺压新建压缩包",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (askEnc == MessageBoxResult.Yes)
        {
            var pwdDlg = new PasswordPromptDialog(Path.GetFileName(saveDlg.FileName)) { Owner = this };
            if (pwdDlg.ShowDialog() == true && !string.IsNullOrEmpty(pwdDlg.EnteredPassword))
            {
                zipPwd = pwdDlg.EnteredPassword;
                if (pwdDlg.SaveToCodebook) SettingsService.AddPassword(zipPwd);
            }
        }

        await FlowScheduler.RunDiskIoAsync(() => ArchiveService.CreateZipFromPaths(openDlg.FileNames, saveDlg.FileName, password: zipPwd));
        OpenFile(saveDlg.FileName);
    }
}
