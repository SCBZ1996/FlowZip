using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using FlowZip.Models;
using FlowZip.Services;
using FlowZip.Views;

namespace FlowZip;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const double DefaultWindowWidth = 1240;
    private const double DefaultWindowHeight = 790;

    private readonly ObservableCollection<WorkspaceTab> _tabs = new();
    private WorkspaceTab? _activeTab;
    private DashboardView? _dashboardView;
    private bool _windowLayoutReady;
    private bool _pendingMaximizeOnLoad;

    public MainWindow(string[] startupArgs)
    {
        InitializeComponent();
        RestoreSavedWindowBounds();
        SourceInitialized += (_, _) => ApplyWin11RoundedCorners();
        TabsItemsControl.ItemsSource = _tabs;
        StateChanged += OnWindowStateChanged;
        SizeChanged += OnWindowBoundsChanged;
        LocationChanged += OnWindowBoundsChanged;
        Closing += (_, _) =>
        {
            PersistCurrentWindowBounds(immediate: true);
            PersistOpenTabsSession(immediate: true);
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        ThemeService.SkinChanged += ApplyAuroraSkinToWindow;
        LocalizationService.LanguageChanged += ApplyLanguageToTabs;
        var activeSkin = ThemeService.ResolveActiveSkin();
        ThemeService.ApplySkin(activeSkin);
        ApplyAuroraSkinToWindow(activeSkin);
        RefreshContextMenuButton();
        Loaded += OnMainWindowLoaded;
        Loaded += (_, _) =>
        {
            if (_pendingMaximizeOnLoad)
            {
                _pendingMaximizeOnLoad = false;
                WindowState = WindowState.Maximized;
            }
            _windowLayoutReady = true;
        };

        // Start with Bandizip-style Dashboard home tab
        OpenDashboardTab();

        // Restore last opened tabs when enabled (default ON)
        RestoreLastTabsIfEnabled(hasCliArgs: startupArgs.Any(a => File.Exists(a) || Directory.Exists(a)));

        // Open any files or folders passed via command line
        foreach (string arg in startupArgs)
        {
            if (File.Exists(arg))
                OpenFile(arg);
            else if (Directory.Exists(arg))
                OpenNewBrowserTab(arg, canClose: true);
        }
    }

    public void HandleExternalArgs(string[] args)
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        foreach (string arg in args)
        {
            if (arg == "--activate") continue;
            if (File.Exists(arg)) OpenFile(arg);
            else if (Directory.Exists(arg)) OpenNewBrowserTab(arg, canClose: true);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.U)
        {
            OnToggleConsoleModeClick(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.W && _activeTab != null && _activeTab.CanClose)
            {
                CloseTab(_activeTab);
                e.Handled = true;
            }
            else if (e.Key == Key.T)
            {
                OpenNewBrowserTab(canClose: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Tab && _tabs.Count > 1 && _activeTab != null)
            {
                int next = (_tabs.IndexOf(_activeTab) + 1) % _tabs.Count;
                ActivateTab(_tabs[next]);
                e.Handled = true;
            }
        }
    }

    private async void OnMainWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (!SettingsService.Current.AutoCheckUpdates) return;
        await Task.Delay(1200);
        try
        {
            var result = await UpdateService.CheckForUpdateAsync();
            if (!result.HasUpdate) return;

            // Optional updates honor IgnoredUpdateVersion; Mandatory major updates NEVER skip
            if (!result.IsMandatory &&
                string.Equals(SettingsService.Current.IgnoredUpdateVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var prompt = new UpdatePromptWindow(result) { Owner = this };
            prompt.ShowDialog();
            if (prompt.ShouldExitApplication)
            {
                System.Windows.Application.Current.Shutdown();
            }
        }
        catch { }
    }

    private void ApplyAuroraSkinToWindow(HolidaySkin skin)
    {
        try
        {
            static System.Windows.Media.Color ParseHex(string hex) =>
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

            BgStop1.Color = ParseHex(skin.BgStart);
            BgStop2.Color = ParseHex(skin.BgMid);
            BgStop3.Color = ParseHex(skin.BgEnd);
            GlowStop1.Color = ParseHex(skin.Glow1);
            GlowStop2.Color = ParseHex(skin.Glow2);
            GlowStop3.Color = ParseHex(skin.Glow3);
            HolidayBadgeText.Text = skin.BadgeText;
            _webConsoleHost?.SetBackdropColor(skin.BgStart);
            PushWebConsoleState();
        }
        catch { }
    }

    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    public bool IsTrueFullscreen { get; private set; }

    public void SetTrueFullscreen(bool enable)
    {
        if (IsTrueFullscreen == enable) return;
        IsTrueFullscreen = enable;
        if (enable)
        {
            _stateBeforeFullscreen = WindowState;
            TitleBarBorder.Visibility = Visibility.Collapsed;
            TitleBarRow.Height = new GridLength(0);
            WindowState = WindowState.Maximized;
        }
        else
        {
            TitleBarRow.Height = new GridLength(48);
            TitleBarBorder.Visibility = Visibility.Visible;
            WindowState = _stateBeforeFullscreen;
        }
    }

    private void ApplyWin11RoundedCorners()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                int roundPref = 2; // DWMWCP_ROUND (Windows 11+)
                DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int));
            }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                int darkMode = 1; // DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 2004+)
                DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));
            }
        }
        catch { }
    }

    private void ApplyLanguageToTabs(AppLanguageOption lang)
    {
        if (BrandZhText != null)
        {
            BrandZhText.Visibility = string.Equals(lang.AppName, "FlowZip", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Collapsed
                : Visibility.Visible;
            BrandZhText.Text = lang.AppName;
        }
        foreach (var tab in _tabs)
        {
            if (tab.UniqueKey == "dashboard") tab.Title = lang.HomeTab;
            else if (tab.UniqueKey == "settings") tab.Title = lang.SettingsTab;
            if (tab.Content is DependencyObject d)
                LocalizationService.LocalizeTree(d);
        }
        RefreshContextMenuButton();
        PushWebConsoleState();
    }

    private void OpenDashboardTab()
    {
        var tab = new WorkspaceTab
        {
            Title = LocalizationService.Current.HomeTab,
            Icon = "🏠",
            UniqueKey = "dashboard",
            Content = CreateHomeTabContent(),
            CanClose = false
        };
        _homeTab = tab;
        AddAndActivateTab(tab);
        UpdateConsoleModeButton();
    }

    private void OpenNewBrowserTab(string? initialDir = null, bool canClose = true)
    {
        var view = new HomeView(
            (path, forceHex) => OpenFile(path, forceHex),
            initialDir,
            OnOpenToolFromBrowser);

        var tab = new WorkspaceTab
        {
            Title = "文件浏览",
            Icon = "📁",
            UniqueKey = $"browser:{Guid.NewGuid():N}",
            Content = view,
            CanClose = canClose
        };
        view.TitleChanged += t => tab.Title = t;
        AddAndActivateTab(tab);
    }

    private void OnOpenToolFromBrowser(string toolName, List<string> paths)
    {
        switch (toolName)
        {
            case "convert": OpenConverterTab(paths); break;
            case "hash": OpenUtilityTab(0, paths); break;
            case "unlock": OpenUtilityTab(1, paths); break;
            case "rename": OpenUtilityTab(2, paths); break;
        }
    }

    private void OpenConverterTab(IEnumerable<string>? files = null)
    {
        AddAndActivateTab(new WorkspaceTab
        {
            Title = "格式转换",
            Icon = "🔄",
            UniqueKey = $"converter:{Guid.NewGuid():N}",
            Content = new ConverterView(files)
        });
    }

    private void OpenCleanerTab(string? initialDir = null)
    {
        var existing = _tabs.FirstOrDefault(t => t.UniqueKey == "cleaner");
        if (existing != null && string.IsNullOrEmpty(initialDir))
        {
            ActivateTab(existing);
            return;
        }
        AddAndActivateTab(new WorkspaceTab
        {
            Title = "清理分析",
            Icon = "🧹",
            UniqueKey = "cleaner",
            Content = new CleanerView(initialDir)
        });
    }

    private void OpenUtilityTab(int subTabIndex, IEnumerable<string>? files = null)
    {
        AddAndActivateTab(new WorkspaceTab
        {
            Title = subTabIndex switch { 0 => "哈希校验", 1 => "解除占用", _ => "批量重命名" },
            Icon = "🛠️",
            UniqueKey = $"utility:{Guid.NewGuid():N}",
            Content = new UtilityView(subTabIndex, files)
        });
    }

    private void OpenLanTransferTab(IEnumerable<string>? files = null)
    {
        AddAndActivateTab(new WorkspaceTab
        {
            Title = "扫码快传",
            Icon = "📱",
            UniqueKey = $"lan:{Guid.NewGuid():N}",
            Content = new LanTransferView(files)
        });
    }

    private void OpenDiffTab()
    {
        AddAndActivateTab(new WorkspaceTab
        {
            Title = "文件对比",
            Icon = "⚖️",
            UniqueKey = $"diff:{Guid.NewGuid():N}",
            Content = new DiffView()
        });
    }

    private void OpenSecurityTab(string? vaultFile = null)
    {
        AddAndActivateTab(new WorkspaceTab
        {
            Title = "加密与粉碎",
            Icon = "🔐",
            UniqueKey = $"security:{Guid.NewGuid():N}",
            Content = new SecurityView(vaultFile)
        });
    }

    private void OpenSettingsTab()
    {
        var existing = _tabs.FirstOrDefault(t => t.UniqueKey == "settings");
        if (existing != null)
        {
            ActivateTab(existing);
            return;
        }
        AddAndActivateTab(new WorkspaceTab
        {
            Title = LocalizationService.Current.SettingsTab,
            Icon = "⚙️",
            UniqueKey = "settings",
            Content = new SettingsInstallView(RefreshContextMenuButton)
        });
    }

    public void OpenFile(string filePath, bool forceHex = false)
    {
        if (!File.Exists(filePath)) return;

        if (!forceHex && filePath.EndsWith(".fze", StringComparison.OrdinalIgnoreCase))
        {
            OpenSecurityTab(filePath);
            return;
        }

        SettingsService.AddRecentFile(filePath);
        _dashboardView?.RefreshRecent();
        PushWebConsoleState();

        string key = $"{(forceHex ? "hex:" : "file:")}{filePath.ToLowerInvariant()}";
        var existing = _tabs.FirstOrDefault(t => t.UniqueKey == key);
        if (existing != null)
        {
            ActivateTab(existing);
            return;
        }

        string fileName = Path.GetFileName(filePath);
        FileKind kind = forceHex ? FileKind.Other : FileClassifier.Classify(filePath);

        WorkspaceTab tab;
        switch (kind)
        {
            case FileKind.Archive:
                var archiveView = new ArchiveView(filePath, OnArchiveDirectPreview);
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "🗜️",
                    UniqueKey = key,
                    Content = archiveView
                };
                break;

            case FileKind.Image:
                var imgView = new ImageViewerView(filePath);
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "🖼️",
                    UniqueKey = key,
                    Content = imgView
                };
                imgView.TitleChanged += t => tab.Title = t;
                break;

            case FileKind.Video:
            case FileKind.Audio:
                var mediaView = new MediaPlayerView(filePath);
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = kind == FileKind.Video ? "🎬" : "🎵",
                    UniqueKey = key,
                    Content = mediaView
                };
                mediaView.TitleChanged += t => tab.Title = t;
                break;

            case FileKind.Table:
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "📊",
                    UniqueKey = key,
                    Content = new DataTableViewerView(filePath)
                };
                break;

            case FileKind.Document:
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "📘",
                    UniqueKey = key,
                    Content = new DocumentViewerView(filePath)
                };
                break;

            case FileKind.Font:
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "🔤",
                    UniqueKey = key,
                    Content = new FontViewerView(filePath)
                };
                break;

            case FileKind.Text:
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "📄",
                    UniqueKey = key,
                    Content = new TextViewerView(filePath, filePath, startInHex: false)
                };
                break;

            default:
                tab = new WorkspaceTab
                {
                    Title = fileName,
                    Icon = "🔢",
                    UniqueKey = key,
                    Content = new TextViewerView(filePath, filePath, startInHex: true)
                };
                break;
        }

        AddAndActivateTab(tab);
    }

    private void OnArchiveDirectPreview(FileEntryItem entry, List<FileEntryItem> siblingItems, string? workingPassword)
    {
        try
        {
            if (entry.Kind == FileKind.Image)
            {
                var siblingImages = siblingItems.Where(i => !i.IsDirectory && i.Kind == FileKind.Image).ToList();
                int startIdx = Math.Max(0, siblingImages.FindIndex(i => i.ArchiveKey == entry.ArchiveKey));
                var displayNames = siblingImages.Select(i => i.Name).ToList();

                var imgView = new ImageViewerView(
                    displayNames,
                    startIdx,
                    idx => ArchiveService.ExtractEntryToTemp(entry.FullPath, siblingImages[idx].ArchiveKey, workingPassword),
                    bookKey: entry.FullPath);

                var tab = new WorkspaceTab
                {
                    Title = entry.Name,
                    Icon = "🖼️",
                    UniqueKey = $"arcimg:{entry.FullPath}:{entry.ArchiveKey}",
                    Content = imgView
                };
                imgView.TitleChanged += t => tab.Title = t;
                AddAndActivateTab(tab);
                return;
            }

            string tempPath = ArchiveService.ExtractEntryToTemp(entry.FullPath, entry.ArchiveKey, workingPassword);
            if (entry.Kind is FileKind.Video or FileKind.Audio)
            {
                var mediaView = new MediaPlayerView(tempPath);
                var tab = new WorkspaceTab
                {
                    Title = $"[包内] {entry.Name}",
                    Icon = entry.Kind == FileKind.Video ? "🎬" : "🎵",
                    UniqueKey = $"arcmedia:{entry.FullPath}:{entry.ArchiveKey}",
                    Content = mediaView
                };
                AddAndActivateTab(tab);
            }
            else if (entry.Kind == FileKind.Archive)
            {
                OpenFile(tempPath);
            }
            else
            {
                bool hex = entry.Kind != FileKind.Text;
                var tab = new WorkspaceTab
                {
                    Title = $"[包内] {entry.Name}",
                    Icon = hex ? "🔢" : "📄",
                    UniqueKey = $"arctext:{entry.FullPath}:{entry.ArchiveKey}",
                    Content = new TextViewerView(tempPath, $"{Path.GetFileName(entry.FullPath)} / {entry.ArchiveKey}", startInHex: hex)
                };
                AddAndActivateTab(tab);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"免解压预览失败：{ex.Message}", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddAndActivateTab(WorkspaceTab tab)
    {
        _tabs.Add(tab);
        ActivateTab(tab);
    }

    private void ActivateTab(WorkspaceTab tab)
    {
        foreach (var t in _tabs)
            t.IsActive = false;
        tab.IsActive = true;
        _activeTab = tab;
        TabContentHost.Content = tab.Content;
        SyncWebConsoleActivity();
        PersistOpenTabsSession();
    }

    private void CloseTab(WorkspaceTab tab)
    {
        if (!tab.CanClose) return;
        int idx = _tabs.IndexOf(tab);
        if (idx < 0) return;

        if (tab.Content is IDisposable disposable)
            disposable.Dispose();

        _tabs.RemoveAt(idx);
        if (_activeTab == tab && _tabs.Count > 0)
            ActivateTab(_tabs[Math.Max(0, idx - 1)]);
    }

    private void OnTabHeaderClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is WorkspaceTab tab)
            ActivateTab(tab);
    }

    private void OnCloseTabClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is WorkspaceTab tab)
            CloseTab(tab);
    }

    private void OnNewBrowserTabClick(object sender, RoutedEventArgs e) => OpenNewBrowserTab(canClose: true);

    private void OnWindowDragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] paths) return;

        foreach (string path in paths)
        {
            if (File.Exists(path))
                OpenFile(path);
            else if (Directory.Exists(path))
                OpenNewBrowserTab(path, canClose: true);
        }
    }

    private void RefreshContextMenuButton()
    {
        PushWebConsoleState();
    }

    private void ToggleSystemContextMenuRegistration()
    {
        bool win11Reg = Win11SparsePackageService.IsInstalled();
        bool classicReg = ContextMenuService.IsRegistered();

        try
        {
            if (win11Reg || classicReg)
            {
                var confirm = System.Windows.MessageBox.Show(
                    "确定要从 Windows 右键菜单中移除「顺压 FlowZip」吗？",
                    "顺压 FlowZip",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;

                if (win11Reg) Win11SparsePackageService.Uninstall();
                if (classicReg) ContextMenuService.Unregister();
                RefreshContextMenuButton();
                System.Windows.MessageBox.Show("已彻底移除右键菜单。", "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (Win11SparsePackageService.IsWindows11 && Win11SparsePackageService.HasMsixPackage)
            {
                ContextMenuService.Unregister();
                Win11SparsePackageService.Install();
                RefreshContextMenuButton();
                System.Windows.MessageBox.Show(
                    "已启用 Windows 11 统一右键菜单（IExplorerCommand + Sparse Package），所有顺压选项已合并在唯一的「顺压 FlowZip」菜单中！",
                    "顺压 FlowZip",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                ContextMenuService.Register();
                RefreshContextMenuButton();
                System.Windows.MessageBox.Show(
                    "已成功注册 Windows 经典右键菜单！",
                    "顺压 FlowZip",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"右键菜单操作失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaxRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseWindowClick(object sender, RoutedEventArgs e)
    {
        PersistCurrentWindowBounds(immediate: true);
        PersistOpenTabsSession(immediate: true);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _webConsoleHost?.Dispose();
        foreach (var tab in _tabs)
        {
            if (tab.Content is IDisposable d) d.Dispose();
        }
        Close();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        MaxRestoreBtn.Content = WindowState == WindowState.Maximized ? "❐" : "☐";
        SyncWebConsoleActivity();
        PersistCurrentWindowBounds();
    }

    private bool _restoringTabs;

    private void RestoreLastTabsIfEnabled(bool hasCliArgs)
    {
        var s = SettingsService.Current;
        if (!s.RestoreLastTabs || s.LastOpenTabs == null || s.LastOpenTabs.Count == 0)
            return;

        _restoringTabs = true;
        try
        {
            foreach (var item in s.LastOpenTabs.Take(16))
            {
                try
                {
                    switch (item.Kind)
                    {
                        case "browser":
                            string dir = !string.IsNullOrWhiteSpace(item.Target) && Directory.Exists(item.Target)
                                ? item.Target
                                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                            OpenNewBrowserTab(dir, canClose: true);
                            break;
                        case "file":
                            if (!string.IsNullOrWhiteSpace(item.Target) && File.Exists(item.Target))
                                OpenFile(item.Target, forceHex: false);
                            break;
                        case "hex":
                            if (!string.IsNullOrWhiteSpace(item.Target) && File.Exists(item.Target))
                                OpenFile(item.Target, forceHex: true);
                            break;
                        case "converter": OpenConverterTab(); break;
                        case "cleaner": OpenCleanerTab(); break;
                        case "utility":
                            int sub = int.TryParse(item.Target, out int idx) ? idx : 0;
                            OpenUtilityTab(sub);
                            break;
                        case "lan": OpenLanTransferTab(); break;
                        case "diff": OpenDiffTab(); break;
                        case "security": OpenSecurityTab(); break;
                        case "settings": OpenSettingsTab(); break;
                    }
                }
                catch { }
            }

            if (!hasCliArgs && s.LastActiveTabIndex >= 0 && s.LastActiveTabIndex < _tabs.Count)
                ActivateTab(_tabs[s.LastActiveTabIndex]);
            else if (!hasCliArgs && _homeTab != null)
                ActivateTab(_homeTab);
        }
        finally
        {
            _restoringTabs = false;
        }
    }

    private void PersistOpenTabsSession(bool immediate = false)
    {
        if (_restoringTabs) return;
        var s = SettingsService.Current;
        if (!s.RestoreLastTabs)
        {
            if (s.LastOpenTabs.Count > 0)
            {
                s.LastOpenTabs.Clear();
                s.LastActiveTabIndex = 0;
                if (immediate) SettingsService.Save();
                else SettingsService.SaveDebounced(400);
            }
            return;
        }

        var saved = new List<SavedTabState>();
        foreach (var tab in _tabs)
        {
            if (tab == _homeTab || tab.UniqueKey == "dashboard") continue;
            if (tab.Content is HomeView hv)
                saved.Add(new SavedTabState("browser", hv.CurrentDirectory));
            else if (tab.UniqueKey.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("file", tab.UniqueKey[5..]));
            else if (tab.UniqueKey.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("hex", tab.UniqueKey[4..]));
            else if (tab.UniqueKey.StartsWith("converter:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("converter", ""));
            else if (tab.UniqueKey == "cleaner")
                saved.Add(new SavedTabState("cleaner", ""));
            else if (tab.UniqueKey.StartsWith("utility:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("utility", "0"));
            else if (tab.UniqueKey.StartsWith("lan:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("lan", ""));
            else if (tab.UniqueKey.StartsWith("diff:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("diff", ""));
            else if (tab.UniqueKey.StartsWith("security:", StringComparison.OrdinalIgnoreCase))
                saved.Add(new SavedTabState("security", ""));
            else if (tab.UniqueKey == "settings")
                saved.Add(new SavedTabState("settings", ""));
        }

        s.LastOpenTabs = saved;
        s.LastActiveTabIndex = _activeTab != null ? Math.Max(0, _tabs.IndexOf(_activeTab)) : 0;
        if (immediate) SettingsService.Save();
        else SettingsService.SaveDebounced(400);
    }

    private void OnWindowBoundsChanged(object? sender, EventArgs e)
    {
        if (_windowLayoutReady)
            PersistCurrentWindowBounds();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_windowLayoutReady || WindowState != WindowState.Normal || IsTrueFullscreen) return;
            if (!IsBoundsFullyVisibleOnAnyScreen(Left, Top, Width, Height))
                ResetWindowSizeToDefault(persist: true);
        });
    }

    private void RestoreSavedWindowBounds()
    {
        var s = SettingsService.Current;
        if (!s.WindowWidth.HasValue || !s.WindowHeight.HasValue)
        {
            ClampDefaultToPrimaryScreen();
            return;
        }

        double w = s.WindowWidth.Value;
        double h = s.WindowHeight.Value;
        bool validSize = !double.IsNaN(w) && !double.IsInfinity(w) && !double.IsNaN(h) && !double.IsInfinity(h)
                         && w >= MinWidth && h >= MinHeight && w <= 6000 && h <= 4000;

        if (!validSize)
        {
            ResetWindowSizeToDefault(persist: true);
            return;
        }

        double left = s.WindowLeft ?? ((SystemParameters.WorkArea.Width - w) / 2.0 + SystemParameters.WorkArea.Left);
        double top = s.WindowTop ?? ((SystemParameters.WorkArea.Height - h) / 2.0 + SystemParameters.WorkArea.Top);

        if (!IsBoundsFullyVisibleOnAnyScreen(left, top, w, h))
        {
            // Window would be clipped, off-screen, or larger than current monitor -> reset to default size
            ResetWindowSizeToDefault(persist: true);
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = w;
        Height = h;
        Left = left;
        Top = top;
        _pendingMaximizeOnLoad = s.WindowMaximized;
    }

    private void PersistCurrentWindowBounds(bool immediate = false)
    {
        if (!_windowLayoutReady || IsTrueFullscreen || WindowState == WindowState.Minimized) return;

        var s = SettingsService.Current;
        if (WindowState == WindowState.Maximized)
        {
            s.WindowMaximized = true;
            var rb = RestoreBounds;
            if (rb.Width >= MinWidth && rb.Height >= MinHeight && !double.IsNaN(rb.Left) && !double.IsNaN(rb.Top))
            {
                s.WindowWidth = Math.Round(rb.Width);
                s.WindowHeight = Math.Round(rb.Height);
                s.WindowLeft = Math.Round(rb.Left);
                s.WindowTop = Math.Round(rb.Top);
            }
        }
        else
        {
            s.WindowMaximized = false;
            if (Width >= MinWidth && Height >= MinHeight && !double.IsNaN(Left) && !double.IsNaN(Top))
            {
                s.WindowWidth = Math.Round(Width);
                s.WindowHeight = Math.Round(Height);
                s.WindowLeft = Math.Round(Left);
                s.WindowTop = Math.Round(Top);
            }
        }
        if (immediate) SettingsService.Save();
        else SettingsService.SaveDebounced(350);
    }

    public void ResetWindowSizeToDefault(bool persist = true)
    {
        bool prevReady = _windowLayoutReady;
        _windowLayoutReady = false;
        try
        {
            WindowState = WindowState.Normal;
            var work = SystemParameters.WorkArea;
            double targetW = Math.Max(MinWidth, Math.Min(DefaultWindowWidth, work.Width - 24));
            double targetH = Math.Max(MinHeight, Math.Min(DefaultWindowHeight, work.Height - 24));
            Width = Math.Round(targetW);
            Height = Math.Round(targetH);
            Left = Math.Round(work.Left + Math.Max(0, (work.Width - Width) / 2.0));
            Top = Math.Round(work.Top + Math.Max(0, (work.Height - Height) / 2.0));

            if (persist)
            {
                var s = SettingsService.Current;
                s.WindowWidth = null;
                s.WindowHeight = null;
                s.WindowLeft = null;
                s.WindowTop = null;
                s.WindowMaximized = false;
                SettingsService.Save();
            }
        }
        finally
        {
            _windowLayoutReady = prevReady;
        }
    }

    private void ClampDefaultToPrimaryScreen()
    {
        var work = SystemParameters.WorkArea;
        if (DefaultWindowWidth > work.Width - 16)
            Width = Math.Max(MinWidth, Math.Round(work.Width - 24));
        if (DefaultWindowHeight > work.Height - 16)
            Height = Math.Max(MinHeight, Math.Round(work.Height - 24));
    }

    private bool IsBoundsFullyVisibleOnAnyScreen(double left, double top, double width, double height)
    {
        if (double.IsNaN(left) || double.IsNaN(top) || double.IsInfinity(left) || double.IsInfinity(top))
            return false;

        double dpiScaleX = 1.0, dpiScaleY = 1.0;
        try
        {
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0.25) dpiScaleX = dpi.DpiScaleX;
            if (dpi.DpiScaleY > 0.25) dpiScaleY = dpi.DpiScaleY;
        }
        catch { }

        const double tol = 12.0; // allow small resize-border tolerance
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var wa = screen.WorkingArea;
            double sLeft = wa.Left / dpiScaleX;
            double sTop = wa.Top / dpiScaleY;
            double sWidth = wa.Width / dpiScaleX;
            double sHeight = wa.Height / dpiScaleY;
            double sRight = sLeft + sWidth;
            double sBottom = sTop + sHeight;

            if (width <= sWidth + tol && height <= sHeight + tol &&
                left >= sLeft - tol && top >= sTop - tol &&
                (left + width) <= sRight + tol && (top + height) <= sBottom + tol)
            {
                return true;
            }
        }
        return false;
    }
}
