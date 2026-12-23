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
    private const string ProgId = "FlowZip.Archive";
    private static readonly string[] DefaultArchiveExts = { ".zip", ".7z", ".rar", ".tar", ".gz", ".cbz" };

    public static string Install(InstallOptions opts)
    {
        string sourceDir = AppContext.BaseDirectory.TrimEnd('\\');
        string targetDir = opts.InstallDirectory.TrimEnd('\\');
        Directory.CreateDirectory(targetDir);

        if (!string.Equals(sourceDir, targetDir, StringComparison.OrdinalIgnoreCase))
        {
            foreach (string file in Directory.EnumerateFiles(sourceDir))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, dest, true);
            }
        }

        string installedExe = Path.Combine(targetDir, "FlowZip.exe");

        if (opts.CreateDesktopShortcut)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            CreateShortcut(Path.Combine(desktop, "顺压 FlowZip.lnk"), installedExe, targetDir, "顺压 FlowZip — 轻量全能文件与媒体终端");
        }

        if (opts.CreateStartMenuShortcut)
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            CreateShortcut(Path.Combine(programs, "顺压 FlowZip.lnk"), installedExe, targetDir, "顺压 FlowZip");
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
            key.SetValue("DisplayVersion", "0.2.0");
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
        if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
        if (File.Exists(startLnk)) File.Delete(startLnk);

        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }
    }

    public static void RegisterArchiveAssociations(string exePath)
    {
        using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            prog.SetValue(string.Empty, "顺压 FlowZip 压缩包");
            using var icon = prog.CreateSubKey("DefaultIcon");
            icon.SetValue(string.Empty, $"\"{exePath}\",0");
            using var cmd = prog.CreateSubKey(@"shell\open\command");
            cmd.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }

        foreach (string ext in DefaultArchiveExts)
        {
            using var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            extKey.SetValue(ProgId, string.Empty);
        }
    }

    public static void UnregisterArchiveAssociations()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{ProgId}", false); } catch { }
        foreach (string ext in DefaultArchiveExts)
        {
            try
            {
                using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids", true);
                extKey?.DeleteValue(ProgId, false);
            }
            catch { }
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
}
