using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FlowZip.Services;

public class InstallOptions
{
    public string InstallDirectory { get; set; } = Directory.Exists(@"D:\")
        ? @"D:\Program Files\FlowZip"
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FlowZip");
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool RegisterContextMenu { get; set; } = true;
    public bool AssociateArchives { get; set; } = true;
}

/// <summary>
/// Bandizip-style one-click user-level installer & uninstaller (no admin required, zero bloat).
/// </summary>
public static class InstallerService
{
    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FlowZip";
    private const string CapabilitiesKeyPath = @"Software\FlowZip\Capabilities";
    private const string ProgIdArchive = "FlowZip.Archive";
    private const string ProgIdImage = "FlowZip.Image";
    private const string ProgIdVideo = "FlowZip.Video";
    private const string ProgIdAudio = "FlowZip.Audio";

    private static readonly string[] ArchiveExts = { ".zip", ".7z", ".rar", ".tar", ".gz", ".cbz" };
    private static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".ico", ".tif", ".tiff" };
    private static readonly string[] VideoExts = { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v" };
    private static readonly string[] AudioExts = { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a" };

    public static string Install(InstallOptions opts)
    {
        string sourceDir = AppContext.BaseDirectory.TrimEnd('\\');
        string targetDir = opts.InstallDirectory.TrimEnd('\\');
        Directory.CreateDirectory(targetDir);

        if (!string.Equals(sourceDir, targetDir, StringComparison.OrdinalIgnoreCase))
        {
            foreach (string stale in Directory.EnumerateFiles(targetDir, "*.flowzip_old"))
            {
                try { File.Delete(stale); } catch { }
            }

            foreach (string file in Directory.EnumerateFiles(sourceDir))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(file));
                try
                {
                    File.Copy(file, dest, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (File.Exists(dest))
                    {
                        string backup = $"{dest}.{DateTime.UtcNow.Ticks}.flowzip_old";
                        File.Move(dest, backup);
                        File.Copy(file, dest, true);
                    }
                    else throw;
                }
            }
        }

        string installedExe = Path.Combine(targetDir, "FlowZip.exe");
        string appName = LocalizationService.Current.AppName;

        if (opts.CreateDesktopShortcut)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            CleanupShortcutsInFolder(desktop);
            CreateShortcut(Path.Combine(desktop, $"{appName}.lnk"), installedExe, targetDir, appName);
        }

        if (opts.CreateStartMenuShortcut)
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CleanupShortcutsInFolder(programs);
            CreateShortcut(Path.Combine(programs, $"{appName}.lnk"), installedExe, targetDir, appName);
        }

        if (opts.RegisterContextMenu)
        {
            ContextMenuService.Unregister();
            if (!(Win11SparsePackageService.IsWindows11 && Win11SparsePackageService.IsInstalled()))
            {
                ContextMenuService.RegisterForExe(installedExe);
            }
        }

        if (opts.AssociateArchives)
        {
            RegisterArchiveAssociations(installedExe);
        }

        // Register in Windows Apps & Features (HKCU Uninstall)
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
        {
            key.SetValue("DisplayName", "顺压 FlowZip");
            key.SetValue("DisplayVersion", "0.0.4");
            key.SetValue("Publisher", "FlowZip Open Source");
            key.SetValue("DisplayIcon", installedExe);
            key.SetValue("InstallLocation", targetDir);
            key.SetValue("UninstallString", $"\"{installedExe}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        return installedExe;
    }

    public static void Uninstall()
    {
        ContextMenuService.Unregister();
        try { Win11SparsePackageService.Uninstall(); } catch { }
        UnregisterArchiveAssociations();

        string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "顺压 FlowZip.lnk");
        string startLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "顺压 FlowZip.lnk");
        CleanupShortcutsInFolder(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        CleanupShortcutsInFolder(Environment.GetFolderPath(Environment.SpecialFolder.Programs));

        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }
    }

    private static readonly string[] KnownShortcutNames = { "顺压 FlowZip.lnk", "顺压.lnk", "順壓.lnk", "FlowZip.lnk" };

    private static void CleanupShortcutsInFolder(string folder)
    {
        foreach (string name in KnownShortcutNames)
        {
            string p = Path.Combine(folder, name);
            if (File.Exists(p)) try { File.Delete(p); } catch { }
        }
    }

    /// <summary>
    /// Live-renames existing FlowZip shortcuts on Desktop & Start Menu when the user switches UI language.
    /// </summary>
    public static void SyncLocalizedShortcutNames(string newAppName)
    {
        string targetFileName = $"{newAppName}.lnk";
        foreach (string folder in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        })
        {
            try
            {
                string dest = Path.Combine(folder, targetFileName);
                foreach (string oldName in KnownShortcutNames)
                {
                    if (string.Equals(oldName, targetFileName, StringComparison.OrdinalIgnoreCase)) continue;
                    string oldPath = Path.Combine(folder, oldName);
                    if (File.Exists(oldPath))
                    {
                        if (!File.Exists(dest))
                            File.Move(oldPath, dest);
                        else
                            File.Delete(oldPath);
                    }
                }
            }
            catch { }
        }
    }

    public static void RegisterArchiveAssociations(string exePath) =>
        RegisterSystemDefaultHandlers(exePath, archives: true, images: true, videos: true, audio: true);

    /// <summary>
    /// Registers FlowZip into Windows 10/11 RegisteredApplications & Capabilities so users can set it as the
    /// official system default Image Viewer, Video Player, Audio Player, and Archiver.
    /// </summary>
    public static void RegisterSystemDefaultHandlers(string exePath, bool archives, bool images, bool videos, bool audio)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return;

        using (var cap = Registry.CurrentUser.CreateSubKey(CapabilitiesKeyPath))
        {
            cap.SetValue("ApplicationName", "顺压 FlowZip");
            cap.SetValue("ApplicationDescription", "Windows 全能压缩解压、图片查看器、视频播放器与多格式文件终端");
        }

        using (var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
        {
            regApps.SetValue("FlowZip", CapabilitiesKeyPath);
        }

        RegisterProgIdGroup(exePath, ProgIdArchive, "顺压 FlowZip 压缩包", ArchiveExts, archives);
        RegisterProgIdGroup(exePath, ProgIdImage, "顺压看图 (图片)", ImageExts, images);
        RegisterProgIdGroup(exePath, ProgIdVideo, "顺压播放器 (视频)", VideoExts, videos);
        RegisterProgIdGroup(exePath, ProgIdAudio, "顺压播放器 (音频)", AudioExts, audio);
    }

    private static void RegisterProgIdGroup(string exePath, string progId, string friendlyName, string[] exts, bool enabled)
    {
        if (!enabled)
        {
            UnregisterProgIdGroup(progId, exts);
            return;
        }

        using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
        {
            prog.SetValue(string.Empty, friendlyName);
            using var icon = prog.CreateSubKey("DefaultIcon");
            icon.SetValue(string.Empty, $"\"{exePath}\",0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }

        using var assoc = Registry.CurrentUser.CreateSubKey($@"{CapabilitiesKeyPath}\FileAssociations");
        foreach (string ext in exts)
        {
            assoc.SetValue(ext, progId);
            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            extKey.SetValue(progId, string.Empty);
        }
    }

    private static void UnregisterProgIdGroup(string progId, string[] exts)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}", false); } catch { }
        try
        {
            using var assoc = Registry.CurrentUser.OpenSubKey($@"{CapabilitiesKeyPath}\FileAssociations", true);
            foreach (string ext in exts)
            {
                assoc?.DeleteValue(ext, false);
                using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids", true);
                extKey?.DeleteValue(progId, false);
            }
        }
        catch { }
    }

    public static void UnregisterArchiveAssociations()
    {
        UnregisterProgIdGroup(ProgIdArchive, ArchiveExts);
        UnregisterProgIdGroup(ProgIdImage, ImageExts);
        UnregisterProgIdGroup(ProgIdVideo, VideoExts);
        UnregisterProgIdGroup(ProgIdAudio, AudioExts);
        try
        {
            using var regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true);
            regApps?.DeleteValue("FlowZip", false);
            Registry.CurrentUser.DeleteSubKeyTree(CapabilitiesKeyPath, false);
        }
        catch { }
    }

    public static void OpenWindowsDefaultAppsSettings()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=FlowZip") { UseShellExecute = true });
                return;
            }
            catch
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                return;
            }
        }

        // Windows 7 / Windows 8 / 8.1 classic Control Panel Default Programs
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("control.exe", "/name Microsoft.DefaultPrograms") { UseShellExecute = true });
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
}
