using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace FlowZip.Services;

public class FileHashResult
{
    public string FilePath { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string Md5 { get; set; } = string.Empty;
    public string Sha1 { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string Crc32 { get; set; } = string.Empty;

    public string? MatchAgainst(string? expectedHash)
    {
        if (string.IsNullOrWhiteSpace(expectedHash)) return null;
        string clean = expectedHash.Trim().Replace(" ", "").Replace("-", "");
        if (string.Equals(clean, Md5, StringComparison.OrdinalIgnoreCase)) return "MD5 匹配";
        if (string.Equals(clean, Sha1, StringComparison.OrdinalIgnoreCase)) return "SHA1 匹配";
        if (string.Equals(clean, Sha256, StringComparison.OrdinalIgnoreCase)) return "SHA256 匹配";
        if (string.Equals(clean, Crc32, StringComparison.OrdinalIgnoreCase)) return "CRC32 匹配";
        return null;
    }
}

public class LockingProcessInfo
{
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string AppDescription { get; set; } = string.Empty;
}

public class RenamePreviewItem
{
    public string OriginalPath { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    public string NewName { get; set; } = string.Empty;
    public string NewPath => Path.Combine(Path.GetDirectoryName(OriginalPath) ?? string.Empty, NewName);
    public string Status { get; set; } = "就绪";
}

public static class FileToolsService
{
    private static readonly uint[] CrcTable = CreateCrc32Table();

    private static uint[] CreateCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    public static FileHashResult ComputeHashes(string filePath, CancellationToken ct = default)
    {
        using var md5 = MD5.Create();
        using var sha1 = SHA1.Create();
        using var sha256 = SHA256.Create();
        uint crc = 0xFFFFFFFFu;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 64);
        byte[] buf = new byte[1024 * 64];
        int read;
        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            md5.TransformBlock(buf, 0, read, null, 0);
            sha1.TransformBlock(buf, 0, read, null, 0);
            sha256.TransformBlock(buf, 0, read, null, 0);
            for (int i = 0; i < read; i++)
                crc = CrcTable[(crc ^ buf[i]) & 0xFF] ^ (crc >> 8);
        }

        md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        crc ^= 0xFFFFFFFFu;

        return new FileHashResult
        {
            FilePath = filePath,
            FileSize = fs.Length,
            Md5 = Convert.ToHexString(md5.Hash!).ToLowerInvariant(),
            Sha1 = Convert.ToHexString(sha1.Hash!).ToLowerInvariant(),
            Sha256 = Convert.ToHexString(sha256.Hash!).ToLowerInvariant(),
            Crc32 = crc.ToString("x8")
        };
    }

    // ========================================================================
    // Windows Native Restart Manager API — Find Locking Processes (File Unlocker)
    // ========================================================================
    private const int CCH_RM_MAX_APP_NAME = 255;
    private const int CCH_RM_MAX_SVC_NAME = 63;
    private const int ERROR_MORE_DATA = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_APP_NAME + 1)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCH_RM_MAX_SVC_NAME + 1)]
        public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint pSessionHandle, uint nFiles, string[] rgsFilenames,
        uint nApplications, [In] RM_UNIQUE_PROCESS[]? rgApplications, uint nServices, string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint dwSessionHandle, out uint pnProcInfoNeeded,
        ref uint pnProcInfo, [In, Out] RM_PROCESS_INFO[]? rgAffectedApps, ref uint lpdwRebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    public static List<LockingProcessInfo> FindLockingProcesses(string targetPath)
    {
        var result = new List<LockingProcessInfo>();
        string[] files = Directory.Exists(targetPath)
            ? Directory.EnumerateFiles(targetPath, "*", SearchOption.TopDirectoryOnly).Take(64).ToArray()
            : new[] { targetPath };

        if (files.Length == 0) return result;

        string key = Guid.NewGuid().ToString("N");
        int res = RmStartSession(out uint handle, 0, key);
        if (res != 0) return result;

        try
        {
            res = RmRegisterResources(handle, (uint)files.Length, files, 0, null, 0, null);
            if (res != 0) return result;

            uint pnProcInfoNeeded = 0;
            uint pnProcInfo = 0;
            uint rebootReasons = 0;
            res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, null, ref rebootReasons);

            if (res == ERROR_MORE_DATA && pnProcInfoNeeded > 0)
            {
                var infos = new RM_PROCESS_INFO[pnProcInfoNeeded];
                pnProcInfo = pnProcInfoNeeded;
                res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, infos, ref rebootReasons);
                if (res == 0)
                {
                    for (int i = 0; i < pnProcInfo; i++)
                    {
                        int pid = infos[i].Process.dwProcessId;
                        string procName = infos[i].strAppName;
                        try
                        {
                            using var p = Process.GetProcessById(pid);
                            procName = p.ProcessName;
                        }
                        catch { }

                        result.Add(new LockingProcessInfo
                        {
                            Pid = pid,
                            ProcessName = procName,
                            AppDescription = infos[i].strAppName
                        });
                    }
                }
            }
        }
        finally
        {
            RmEndSession(handle);
        }

        return result;
    }

    public static void KillProcess(int pid)
    {
        using var proc = Process.GetProcessById(pid);
        proc.Kill(true);
        proc.WaitForExit(3000);
    }

    // ========================================================================
    // Batch Rename Engine (Regex, Prefix/Suffix, Numbering, Date, Undo)
    // ========================================================================
    public static List<RenamePreviewItem> BuildRenamePreview(
        IEnumerable<string> paths,
        string findText,
        string replaceText,
        bool useRegex,
        string prefix,
        string suffix,
        bool addSequence,
        int startNumber,
        int padDigits)
    {
        var list = new List<RenamePreviewItem>();
        int seq = startNumber;
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in paths)
        {
            string origName = Path.GetFileName(path);
            bool isDir = Directory.Exists(path);
            string baseName = isDir ? origName : Path.GetFileNameWithoutExtension(path);
            string ext = isDir ? string.Empty : Path.GetExtension(path);

            string newBase = baseName;
            if (!string.IsNullOrEmpty(findText))
            {
                try
                {
                    newBase = useRegex
                        ? Regex.Replace(newBase, findText, replaceText ?? string.Empty)
                        : newBase.Replace(findText, replaceText ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                }
                catch { }
            }

            string dateTag = (isDir ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path)).ToString("yyyyMMdd");
            string pfx = (prefix ?? string.Empty).Replace("{date}", dateTag);
            string sfx = (suffix ?? string.Empty).Replace("{date}", dateTag);
            string seqStr = addSequence ? seq.ToString($"D{Math.Clamp(padDigits, 1, 6)}") : string.Empty;
            seq++;

            string newName = $"{pfx}{newBase}{sfx}{seqStr}{ext}";
            string status = string.Equals(origName, newName, StringComparison.Ordinal) ? "无变化" : "待重命名";
            string newFull = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, newName);

            if (status == "待重命名" && !seenTargets.Add(newFull))
                status = "⚠️ 重名冲突";

            list.Add(new RenamePreviewItem
            {
                OriginalPath = path,
                OriginalName = origName,
                NewName = newName,
                Status = status
            });
        }

        return list;
    }

    public static List<(string OldPath, string NewPath)> ExecuteBatchRename(IEnumerable<RenamePreviewItem> items)
    {
        var applied = new List<(string OldPath, string NewPath)>();
        foreach (var item in items.Where(i => i.Status == "待重命名"))
        {
            if (File.Exists(item.OriginalPath))
            {
                File.Move(item.OriginalPath, item.NewPath);
                applied.Add((item.OriginalPath, item.NewPath));
            }
            else if (Directory.Exists(item.OriginalPath))
            {
                Directory.Move(item.OriginalPath, item.NewPath);
                applied.Add((item.OriginalPath, item.NewPath));
            }
        }
        return applied;
    }

    public static void UndoBatchRename(IEnumerable<(string OldPath, string NewPath)> history)
    {
        foreach (var (oldPath, newPath) in history.Reverse())
        {
            if (File.Exists(newPath))
                File.Move(newPath, oldPath);
            else if (Directory.Exists(newPath))
                Directory.Move(newPath, oldPath);
        }
    }
}
