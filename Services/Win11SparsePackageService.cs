using System.Diagnostics;
using System.IO;

namespace FlowZip.Services;

/// <summary>
/// Manages Windows 11 top-level modern context menu registration via MSIX Sparse Package.
/// </summary>
public static class Win11SparsePackageService
{
    public const string PackageName = "FlowZip.ShellExtension";

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    public static string ExpectedMsixPath =>
        Path.Combine(AppContext.BaseDirectory, "FlowZip.Sparse.msix");

    public static bool HasMsixPackage => File.Exists(ExpectedMsixPath);

    private static bool? _cachedInstalled;
    private static DateTime _cacheAtUtc = DateTime.MinValue;

    /// <summary>
    /// Fast, zero-process-spawn (<0.1ms) check against Windows AppModel Registry,
    /// preventing UI thread freezes caused by spawning powershell.exe on every state refresh.
    /// </summary>
    public static bool IsInstalled()
    {
        if (!IsWindows11) return false;
        if (_cachedInstalled.HasValue && (DateTime.UtcNow - _cacheAtUtc).TotalSeconds < 30)
            return _cachedInstalled.Value;

        bool found = false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (key != null)
            {
                string prefix = PackageName + "_";
                foreach (string sub in key.GetSubKeyNames())
                {
                    if (sub.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
            }
        }
        catch { found = false; }

        _cachedInstalled = found;
        _cacheAtUtc = DateTime.UtcNow;
        return found;
    }

    public static void InvalidateCache() => _cachedInstalled = null;

    public static void Install()
    {
        if (!HasMsixPackage)
            throw new FileNotFoundException($"未找到 {ExpectedMsixPath}，请先运行 Packaging\\Build-Win11ContextMenu.ps1 完成打包。");

        string appDir = AppContext.BaseDirectory.TrimEnd('\\');
        string cmd = $"Get-AppxPackage -Name '{PackageName}' -ErrorAction SilentlyContinue | Remove-AppxPackage; " +
                     $"Add-AppxPackage -Path '{ExpectedMsixPath}' -ExternalLocation '{appDir}'";
        RunPowerShell(cmd, throwOnError: true);
        InvalidateCache();
    }

    public static void Uninstall()
    {
        RunPowerShell($"Get-AppxPackage -Name '{PackageName}' -ErrorAction SilentlyContinue | Remove-AppxPackage", throwOnError: true);
        InvalidateCache();
    }

    private static string RunPowerShell(string script, bool throwOnError = false)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 PowerShell。");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(15000);

        if (throwOnError && proc.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"PowerShell 退出码: {proc.ExitCode}" : stderr.Trim());

        return stdout.Trim();
    }
}
