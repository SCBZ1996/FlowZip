using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FlowZipSetup;

public partial class SetupWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool MoveFileEx(string lpExistingFileName, string? lpNewFileName, int dwFlags);
    private const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

    private string _installedExePath = string.Empty;
    private SetupLanguagePack _lang = SetupLocalization.DetectSystemLanguage();
    private string _selectedLangCode = "auto";

    public SetupWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyWin11RoundedCorners();

        InstallDirBox.Text = Directory.Exists(@"D:\")
            ? @"D:\Program Files\FlowZip"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FlowZip");

        var choices = SetupLocalization.GetSelectableChoices();
        LangComboBox.ItemsSource = choices;
        LangComboBox.SelectedIndex = 0; // Default: 自动识别 (Auto Detect)
        ApplyLanguage(_lang);
    }

    private void ApplyWin11RoundedCorners()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                int roundPref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int));
            }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                int darkMode = 1;
                DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));
            }
        }
        catch { }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LangComboBox.SelectedItem is SetupLanguageChoice choice)
        {
            _selectedLangCode = choice.Code;
            _lang = choice.Pack;
            ApplyLanguage(_lang);
        }
    }

    private void ApplyLanguage(SetupLanguagePack lang)
    {
        Title = lang.WindowTitle;
        TitleBarText.Text = lang.WindowTitle;
        AppNameText.Text = lang.AppNameMain;
        BadgeText.Text = lang.BadgeText;
        SubtitleText.Text = lang.Subtitle;
        DirLabelText.Text = lang.DirLabel;
        BrowseBtn.Content = lang.BrowseBtn;
        OptionsLabelText.Text = lang.OptionsLabel;
        DesktopCheck.Content = lang.OptDesktop;
        StartMenuCheck.Content = lang.OptStartMenu;
        ContextMenuCheck.Content = lang.OptContextMenu;
        AssociateCheck.Content = lang.OptAssociate;
        FooterHintText.Text = lang.FooterHint;
        InstallBtn.Content = lang.InstallBtn;
        LaunchBtn.Content = lang.LaunchBtn;
        BuildQuickDriveButtons();
    }

    private void BuildQuickDriveButtons()
    {
        DriveButtonsPanel.Children.Clear();
        var drives = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed).ToList();
        foreach (var drive in drives)
        {
            string root = drive.RootDirectory.FullName;
            double freeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024 * 1024), 0);
            string freeText = string.Format(_lang.FreeSpaceFmt, freeGb);
            var driveIcon = new System.Windows.Shapes.Path
            {
                Width = 15,
                Height = 15,
                Stretch = System.Windows.Media.Stretch.Uniform,
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x93, 0xB8, 0xE6)),
                StrokeThickness = 1.65,
                StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
                StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
                StrokeLineJoin = System.Windows.Media.PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
                Data = System.Windows.Media.Geometry.Parse("M3,6 L21,6 L21,18 L3,18 Z M3,13 L21,13 M7,15.5 L8.5,15.5 M11,15.5 L12.5,15.5")
            };
            var contentPanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            contentPanel.Children.Add(driveIcon);
            contentPanel.Children.Add(new TextBlock
            {
                Text = $"{root.TrimEnd('\\')} ({freeText})",
                VerticalAlignment = VerticalAlignment.Center
            });
            var btn = new System.Windows.Controls.Button
            {
                Style = (Style)FindResource("GlassBtn"),
                Content = contentPanel,
                Padding = new Thickness(13, 6, 14, 6),
                Margin = new Thickness(0, 0, 9, 4),
                FontSize = 13.5,
                Tag = root
            };
            btn.Click += (s, _) =>
            {
                if (s is System.Windows.Controls.Button b && b.Tag is string driveRoot)
                    InstallDirBox.Text = Path.Combine(driveRoot, "Program Files", "FlowZip");
            };
            DriveButtonsPanel.Children.Add(btn);
        }
        UpdateDriveButtonsSelection();
    }

    private void OnInstallDirChanged(object sender, TextChangedEventArgs e) => UpdateDriveButtonsSelection();

    private void UpdateDriveButtonsSelection()
    {
        if (DriveButtonsPanel == null) return;
        string? activeRoot = null;
        try
        {
            string txt = InstallDirBox.Text.Trim();
            if (!string.IsNullOrEmpty(txt))
                activeRoot = Path.GetPathRoot(txt);
        }
        catch { }

        var normalStyle = (Style)FindResource("GlassBtn");
        var selectedStyle = (Style)FindResource("GlassBtnSelected");

        foreach (var child in DriveButtonsPanel.Children)
        {
            if (child is System.Windows.Controls.Button btn && btn.Tag is string driveRoot)
            {
                bool isSelected = !string.IsNullOrEmpty(activeRoot) &&
                                  string.Equals(driveRoot.TrimEnd('\\'), activeRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                btn.Style = isSelected ? selectedStyle : normalStyle;
            }
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = _lang.PickFolderTitle,
            UseDescriptionForTitle = true,
            SelectedPath = InstallDirBox.Text
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            InstallDirBox.Text = dlg.SelectedPath;
    }

    private async void OnInstallClick(object sender, RoutedEventArgs e)
    {
        string targetDir = InstallDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir)) return;

        bool createDesktop = DesktopCheck.IsChecked == true;
        bool createStart = StartMenuCheck.IsChecked == true;
        bool regContext = ContextMenuCheck.IsChecked == true;
        bool regAssoc = AssociateCheck.IsChecked == true;
        var lang = _lang;

        InstallBtn.IsEnabled = false;
        InstallDirBox.IsEnabled = false;
        LangComboBox.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;

        var progress = new Progress<(int Pct, string Msg)>(p =>
        {
            InstallProgress.Value = p.Pct;
            PercentText.Text = $"{p.Pct}%";
            StatusText.Text = p.Msg;
        });

        string langToSave = _selectedLangCode;
        try
        {
            await Task.Run(() => RunInstall(targetDir, createDesktop, createStart, regContext, regAssoc, lang, langToSave, progress));
            _installedExePath = Path.Combine(targetDir, "FlowZip.exe");

            InstallProgress.Value = 100;
            PercentText.Text = "100%";
            StatusText.Text = lang.StatusDone;
            InstallBtn.Visibility = Visibility.Collapsed;
            LaunchBtn.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            InstallDirBox.IsEnabled = true;
            LangComboBox.IsEnabled = true;
            StatusText.Text = lang.StatusFailed;
            System.Windows.MessageBox.Show($"{lang.StatusFailed}:\n{ex.Message}", lang.WindowTitle, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void RunInstall(
        string targetDir,
        bool createDesktop,
        bool createStart,
        bool regContext,
        bool regAssoc,
        SetupLanguagePack lang,
        string langCodeToSave,
        IProgress<(int Pct, string Msg)> progress)
    {
        progress.Report((5, lang.StatusClosing));
        foreach (var p in Process.GetProcessesByName("FlowZip"))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        Directory.CreateDirectory(targetDir);

        // Best-effort cleanup of leftover .flowzip_old files from previous hot-upgrades
        foreach (string stale in Directory.EnumerateFiles(targetDir, "*.flowzip_old", SearchOption.AllDirectories))
        {
            try { File.Delete(stale); } catch { }
        }

        progress.Report((15, lang.StatusExtracting));
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FlowZipSetup.Payload.app.zip")
            ?? throw new InvalidOperationException("Missing embedded app.zip payload.");

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        int total = Math.Max(1, zip.Entries.Count);
        int idx = 0;

        foreach (var entry in zip.Entries)
        {
            string destPath = Path.Combine(targetDir, entry.FullName);
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destPath);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                SafeExtractEntry(entry, destPath);
            }
            idx++;
            int pct = 15 + (idx * 65 / total);
            progress.Report((pct, string.Format(lang.StatusDeployingFmt, entry.Name)));
        }

        // Persist selected language ("auto" by default unless user explicitly picked another language)
        SaveSelectedLanguage(langCodeToSave);

        string exePath = Path.Combine(targetDir, "FlowZip.exe");
        string shortcutBaseName = lang.AppNameMain; // e.g. "顺压" (zh-CN), "順壓" (zh-TW), "FlowZip" (en-US/ja/ko/etc.)
        string[] legacyLnkNames = { "顺压 FlowZip.lnk", "顺压.lnk", "順壓.lnk", "FlowZip.lnk" };

        if (createDesktop)
        {
            progress.Report((84, lang.StatusDesktop));
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            foreach (string old in legacyLnkNames)
            {
                string p = Path.Combine(desktop, old);
                if (File.Exists(p)) try { File.Delete(p); } catch { }
            }
            CreateShortcut(Path.Combine(desktop, $"{shortcutBaseName}.lnk"), exePath, targetDir, shortcutBaseName);
        }

        if (createStart)
        {
            progress.Report((88, lang.StatusStartMenu));
            string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            foreach (string old in legacyLnkNames)
            {
                string p = Path.Combine(startMenu, old);
                if (File.Exists(p)) try { File.Delete(p); } catch { }
            }
            CreateShortcut(Path.Combine(startMenu, $"{shortcutBaseName}.lnk"), exePath, targetDir, shortcutBaseName);
        }

        if (regContext)
        {
            progress.Report((92, lang.StatusContext));
            // Always clean legacy split keys first
            CleanupLegacyContextMenus();
            // On Win11 with Sparse Package, IExplorerCommand already covers BOTH modern & classic menus as a single unified entry
            if (!TryRegisterWin11SparsePackage(targetDir))
            {
                RegisterContextMenus(exePath);
            }
        }

        if (regAssoc)
        {
            progress.Report((96, lang.StatusAssociate));
            RegisterArchiveAssociations(exePath);
        }

        progress.Report((98, lang.StatusUninstallReg));
        using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FlowZip"))
        {
            key.SetValue("DisplayName", "顺压 FlowZip");
            key.SetValue("DisplayVersion", "0.0.5");
            key.SetValue("Publisher", "FlowZip Open Source");
            key.SetValue("DisplayIcon", exePath);
            key.SetValue("InstallLocation", targetDir);
            key.SetValue("UninstallString", $"\"{exePath}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    private static void SafeExtractEntry(ZipArchiveEntry entry, string destPath)
    {
        try
        {
            entry.ExtractToFile(destPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows allows renaming an in-use DLL (e.g. FlowZip.ShellExtension.dll loaded by explorer.exe)
            if (File.Exists(destPath))
            {
                string backupPath = $"{destPath}.{DateTime.UtcNow.Ticks}.flowzip_old";
                File.Move(destPath, backupPath);
                try { MoveFileEx(backupPath, null, MOVEFILE_DELAY_UNTIL_REBOOT); } catch { }
                entry.ExtractToFile(destPath, overwrite: true);
            }
            else
            {
                throw;
            }
        }
    }

    private static void SaveSelectedLanguage(string langCode)
    {
        try
        {
            string cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip");
            Directory.CreateDirectory(cfgDir);
            string cfgFile = Path.Combine(cfgDir, "language.json");
            File.WriteAllText(cfgFile, JsonSerializer.Serialize(new { Language = langCode }));
        }
        catch { }
    }

    private static void CleanupLegacyContextMenus()
    {
        string[] exts = { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cbz", ".cbr" };
        foreach (string ext in exts)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\SystemFileAssociations\{ext}\shell\FlowZipArchiveMenu", false); } catch { }
        }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\*\shell\FlowZipMenu", false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Directory\shell\FlowZipMenu", false); } catch { }
    }

    private static void RegisterContextMenus(string exe)
    {
        const string archiveAppliesTo =
            "System.FileExtension:=.zip OR System.FileExtension:=.7z OR System.FileExtension:=.rar OR " +
            "System.FileExtension:=.tar OR System.FileExtension:=.gz OR System.FileExtension:=.tgz OR " +
            "System.FileExtension:=.bz2 OR System.FileExtension:=.xz OR System.FileExtension:=.cbz OR System.FileExtension:=.cbr";
        const string nonArchiveAppliesTo = "NOT (" + archiveAppliesTo + ")";

        string allFiles = @"Software\Classes\*\shell\FlowZipMenu";
        CreateParentMenu(allFiles, "顺压 FlowZip", exe);
        AddSubCommand(allFiles, "01_SmartExtract", "⚡ 智能解压（推荐）", $"\"{exe}\" --smart-extract \"%1\"", exe, archiveAppliesTo);
        AddSubCommand(allFiles, "02_ExtractHere", "📂 解压到当前文件夹", $"\"{exe}\" --extract-here \"%1\"", exe, archiveAppliesTo);
        AddSubCommand(allFiles, "03_ExtractFolder", "📁 解压到同名文件夹", $"\"{exe}\" --extract-folder \"%1\"", exe, archiveAppliesTo);
        AddSubCommand(allFiles, "04_ExtractTo", "🎯 解压到指定位置...", $"\"{exe}\" --extract-to \"%1\"", exe, archiveAppliesTo);
        AddSubCommand(allFiles, "05_OpenPreview", "👁 免解压直看 / 打开", $"\"{exe}\" \"%1\"", exe, archiveAppliesTo);
        AddSubCommand(allFiles, "06_CompressZip", "🗜️ 快速压缩为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe, nonArchiveAppliesTo);
        AddSubCommand(allFiles, "07_Open", "👁 用顺压打开", $"\"{exe}\" \"%1\"", exe, nonArchiveAppliesTo);

        string dirs = @"Software\Classes\Directory\shell\FlowZipMenu";
        CreateParentMenu(dirs, "顺压 FlowZip", exe);
        AddSubCommand(dirs, "01_CompressZip", "🗜️ 压缩文件夹为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe);
        AddSubCommand(dirs, "02_Open", "📁 用顺压浏览文件夹", $"\"{exe}\" \"%1\"", exe);
    }

    private static bool TryRegisterWin11SparsePackage(string targetDir)
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;
        string msix = Path.Combine(targetDir, "FlowZip.Sparse.msix");
        if (!File.Exists(msix)) return false;

        try
        {
            string cmd = $"Get-AppxPackage -Name 'FlowZip.ShellExtension' -ErrorAction SilentlyContinue | Remove-AppxPackage; " +
                         $"Add-AppxPackage -Path '{msix}' -ExternalLocation '{targetDir.TrimEnd('\\')}'";
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{cmd.Replace("\"", "\\\"")}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(12000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void CreateParentMenu(string regPath, string label, string exe)
    {
        using var parent = Registry.CurrentUser.CreateSubKey(regPath);
        parent.SetValue("MUIVerb", label);
        parent.SetValue("Icon", $"\"{exe}\",0");
        parent.SetValue("SubCommands", string.Empty);
    }

    private static void AddSubCommand(string parentPath, string keyName, string label, string cmdLine, string exe, string? appliesTo = null)
    {
        using var item = Registry.CurrentUser.CreateSubKey($@"{parentPath}\shell\{keyName}");
        item.SetValue("MUIVerb", label);
        item.SetValue("Icon", $"\"{exe}\",0");
        if (!string.IsNullOrEmpty(appliesTo))
            item.SetValue("AppliesTo", appliesTo);
        using var cmd = item.CreateSubKey("command");
        cmd.SetValue(string.Empty, cmdLine);
    }

    private static void RegisterArchiveAssociations(string exe)
    {
        const string progId = "FlowZip.Archive";
        using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
        {
            prog.SetValue(string.Empty, "顺压 FlowZip 压缩包");
            using var icon = prog.CreateSubKey("DefaultIcon");
            icon.SetValue(string.Empty, $"\"{exe}\",0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue(string.Empty, $"\"{exe}\" \"%1\"");
        }
        foreach (string ext in new[] { ".zip", ".7z", ".rar", ".tar", ".gz", ".cbz" })
        {
            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            extKey.SetValue(progId, string.Empty);
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetExe, string workingDir, string description)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(shortcutPath);
            lnk.TargetPath = targetExe;
            lnk.WorkingDirectory = workingDir;
            lnk.Description = description;
            lnk.IconLocation = $"{targetExe},0";
            lnk.Save();
            Marshal.FinalReleaseComObject(lnk);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private void OnLaunchClick(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_installedExePath))
            Process.Start(new ProcessStartInfo(_installedExePath) { UseShellExecute = true });
        Close();
    }

    private void OnTitleBarMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
