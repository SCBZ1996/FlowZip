using System.IO;
using System.IO.Compression;
using FlowZip.Models;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace FlowZip.Services;

public class ArchiveStats
{
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public long TotalUncompressedSize { get; set; }
    public long TotalCompressedSize { get; set; }
    public string FormatName { get; set; } = string.Empty;
    public bool IsEncrypted { get; set; }
    public string? UsedPassword { get; set; }

    public double RatioPercent => TotalUncompressedSize > 0
        ? Math.Clamp(100.0 * TotalCompressedSize / TotalUncompressedSize, 0, 100)
        : 0;
}

public readonly record struct TaskProgressInfo(int Percent, string CurrentItem);

public class ArchivePasswordRequiredException : Exception
{
    public ArchivePasswordRequiredException(string message) : base(message) { }
}

public static class ArchiveService
{
    private static readonly string TempCacheRoot = Path.Combine(Path.GetTempPath(), "FlowZip_PreviewCache");

    public static void CleanupTempCache()
    {
        try
        {
            if (Directory.Exists(TempCacheRoot))
                Directory.Delete(TempCacheRoot, true);
        }
        catch { }
    }

    public static void PruneTempCache(long maxBytes = 200L * 1024 * 1024)
        => FlowScheduler.PrunePreviewCache(TempCacheRoot, maxBytes);

    private static string StableShortHash(string input)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(hash, 0, 6);
    }

    static ArchiveService()
    {
        try { System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); } catch { }
    }

    private static IArchive OpenWithPassword(string archivePath, string? password, int? encodingCodePage = null)
    {
        var opts = new ReaderOptions();
        if (!string.IsNullOrEmpty(password))
            opts.Password = password;
        if (encodingCodePage.HasValue && encodingCodePage.Value > 0)
        {
            try
            {
                var enc = System.Text.Encoding.GetEncoding(encodingCodePage.Value);
                opts.ArchiveEncoding = new SharpCompress.Common.ArchiveEncoding { Default = enc, Forced = enc };
            }
            catch { }
        }
        return ArchiveFactory.Open(archivePath, opts);
    }

    public static string? TryReadClipboardPassword()
    {
        try
        {
            string? clip = null;
            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                app.Dispatcher.Invoke(() => { if (System.Windows.Clipboard.ContainsText()) clip = System.Windows.Clipboard.GetText(); });
            else if (System.Windows.Clipboard.ContainsText())
                clip = System.Windows.Clipboard.GetText();
            return clip;
        }
        catch { return null; }
    }

    /// <summary>
    /// Tries opening & validating an archive with explicit password, no password, clipboard sniff,
    /// then hit-ranked user + community password book with a 3-second circuit breaker.
    /// </summary>
    public static string? ResolveWorkingPassword(string archivePath, string? explicitPassword = null)
    {
        var candidates = new List<string?>();
        if (!string.IsNullOrEmpty(explicitPassword)) candidates.Add(explicitPassword);
        candidates.Add(null);

        string? clip = TryReadClipboardPassword();
        foreach (string pwd in PasswordBookService.BuildOrderedCandidates(clip))
        {
            if (!candidates.Contains(pwd)) candidates.Add(pwd);
        }

        bool sawEncrypted = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        foreach (string? pwd in candidates)
        {
            if (pwd != null && pwd != explicitPassword && sw.ElapsedMilliseconds > 3000)
                break; // 3-second circuit breaker to prevent UI hang on slow KDF archives

            try
            {
                using var archive = OpenWithPassword(archivePath, pwd);
                var firstFile = archive.Entries.FirstOrDefault(e => !e.IsDirectory);
                if (firstFile != null)
                {
                    if (firstFile.IsEncrypted) sawEncrypted = true;
                    using var stream = firstFile.OpenEntryStream();
                    byte[] probe = new byte[64];
                    _ = stream.Read(probe, 0, probe.Length);
                }
                if (!string.IsNullOrEmpty(pwd))
                    PasswordBookService.RecordHit(pwd);
                return pwd;
            }
            catch (CryptographicException) { sawEncrypted = true; }
            catch (InvalidFormatException) { sawEncrypted = true; }
            catch { if (pwd != null) sawEncrypted = true; }
        }

        if (sawEncrypted)
            throw new ArchivePasswordRequiredException("压缩包已加密，常用密码本与剪贴板均未匹配，请输入解压密码。");

        return null;
    }

    public static (List<FileEntryItem> AllEntries, ArchiveStats Stats) ReadArchiveIndex(string archivePath, string? explicitPassword = null, int? encodingCodePage = null)
    {
        string? workingPwd = ResolveWorkingPassword(archivePath, explicitPassword);
        var entries = new List<FileEntryItem>();
        var stats = new ArchiveStats { UsedPassword = workingPwd };

        using var archive = OpenWithPassword(archivePath, workingPwd, encodingCodePage);
        stats.FormatName = archive.Type.ToString().ToUpperInvariant();

        foreach (var entry in archive.Entries)
        {
            string normalizedKey = (entry.Key ?? string.Empty).Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(normalizedKey)) continue;

            if (entry.IsEncrypted) stats.IsEncrypted = true;
            bool isDir = entry.IsDirectory || normalizedKey.EndsWith('/');
            string trimmed = normalizedKey.TrimEnd('/');
            string name = trimmed.Contains('/') ? trimmed[(trimmed.LastIndexOf('/') + 1)..] : trimmed;

            if (isDir)
            {
                stats.FolderCount++;
            }
            else
            {
                stats.FileCount++;
                stats.TotalUncompressedSize += entry.Size;
                stats.TotalCompressedSize += entry.CompressedSize;
            }

            entries.Add(new FileEntryItem
            {
                Name = name,
                FullPath = archivePath,
                ArchiveKey = trimmed,
                IsDirectory = isDir,
                Kind = FileClassifier.Classify(name, isDir),
                Size = entry.Size,
                CompressedSize = entry.CompressedSize,
                ModifiedTime = entry.LastModifiedTime
            });
        }

        return (entries, stats);
    }

    public static (bool Ok, int CheckedFiles, string Message) TestArchiveIntegrity(string archivePath, string? password = null, CancellationToken ct = default)
    {
        try
        {
            string? pwd = ResolveWorkingPassword(archivePath, password);
            using var archive = OpenWithPassword(archivePath, pwd);
            int checkedCount = 0;
            byte[] buf = new byte[65536];
            foreach (var entry in archive.Entries.Where(e => !e.IsDirectory))
            {
                ct.ThrowIfCancellationRequested();
                using var s = entry.OpenEntryStream();
                while (s.Read(buf, 0, buf.Length) > 0)
                    ct.ThrowIfCancellationRequested();
                checkedCount++;
            }
            return (true, checkedCount, $"校验通过！共验证 {checkedCount} 个文件，压缩包完整无损坏。");
        }
        catch (Exception ex)
        {
            return (false, 0, $"校验失败：{ex.Message}");
        }
    }

    public static List<FileEntryItem> GetChildrenAtPath(List<FileEntryItem> allEntries, string currentVirtualDir)
    {
        string prefix = string.IsNullOrEmpty(currentVirtualDir)
            ? string.Empty
            : currentVirtualDir.Trim('/') + "/";

        var folders = new Dictionary<string, FileEntryItem>(StringComparer.OrdinalIgnoreCase);
        var files = new List<FileEntryItem>();

        foreach (var item in allEntries)
        {
            if (!string.IsNullOrEmpty(prefix) && !item.ArchiveKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            string relative = string.IsNullOrEmpty(prefix) ? item.ArchiveKey : item.ArchiveKey[prefix.Length..];
            if (string.IsNullOrEmpty(relative)) continue;

            int slashIdx = relative.IndexOf('/');
            if (slashIdx >= 0)
            {
                string folderName = relative[..slashIdx];
                string folderKey = prefix + folderName;
                if (!folders.ContainsKey(folderKey))
                {
                    folders[folderKey] = new FileEntryItem
                    {
                        Name = folderName,
                        FullPath = item.FullPath,
                        ArchiveKey = folderKey,
                        IsDirectory = true,
                        Kind = FileKind.Folder,
                        ModifiedTime = item.ModifiedTime
                    };
                }
            }
            else if (item.IsDirectory)
            {
                if (!folders.ContainsKey(item.ArchiveKey))
                    folders[item.ArchiveKey] = item;
            }
            else
            {
                files.Add(item);
            }
        }

        return folders.Values
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Concat(files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public static string ExtractEntryToTemp(string archivePath, string archiveKey, string? password = null)
    {
        Directory.CreateDirectory(TempCacheRoot);
        var fi = new FileInfo(archivePath);
        string archiveHash = StableShortHash($"{archivePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}");
        string safeFileName = Path.GetFileName(archiveKey);
        string entryHash = StableShortHash(archiveKey);
        string targetDir = Path.Combine(TempCacheRoot, archiveHash, entryHash);
        Directory.CreateDirectory(targetDir);
        string destPath = Path.Combine(targetDir, safeFileName);

        if (File.Exists(destPath) && new FileInfo(destPath).Length > 0)
            return destPath;

        string? pwd = password ?? ResolveWorkingPassword(archivePath);
        using var archive = OpenWithPassword(archivePath, pwd);
        var match = archive.Entries.FirstOrDefault(e =>
            !e.IsDirectory &&
            string.Equals((e.Key ?? string.Empty).Replace('\\', '/').Trim('/'),
                          archiveKey.Trim('/'),
                          StringComparison.OrdinalIgnoreCase));

        if (match == null)
            throw new FileNotFoundException($"压缩包内未找到文件: {archiveKey}");

        FlowScheduler.AtomicWriteFile(destPath, tmpPath =>
        {
            using var entryStream = match.OpenEntryStream();
            using var fs = File.Create(tmpPath);
            entryStream.CopyTo(fs);
        });
        _ = Task.Run(() => PruneTempCache());
        return destPath;
    }

    public static string GetArchiveBaseFolderName(string archivePath)
    {
        string folderName = Path.GetFileNameWithoutExtension(archivePath);
        if (folderName.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            folderName = Path.GetFileNameWithoutExtension(folderName);
        return string.IsNullOrWhiteSpace(folderName) ? "Extracted" : folderName;
    }

    public static string SmartExtract(
        string archivePath,
        string? targetParentDir = null,
        IProgress<TaskProgressInfo>? progress = null,
        CancellationToken ct = default,
        string? password = null,
        int? encodingCodePage = null)
    {
        string? workingPwd = ResolveWorkingPassword(archivePath, password);
        string parentDir = targetParentDir ?? Path.GetDirectoryName(archivePath) ?? Environment.CurrentDirectory;
        var rootItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var archive = OpenWithPassword(archivePath, workingPwd, encodingCodePage))
        {
            foreach (var entry in archive.Entries)
            {
                string key = (entry.Key ?? string.Empty).Replace('\\', '/').Trim('/');
                if (string.IsNullOrEmpty(key)) continue;
                int slash = key.IndexOf('/');
                rootItems.Add(slash >= 0 ? key[..slash] : key);
                if (rootItems.Count > 1) break;
            }
        }

        string destinationDir = rootItems.Count == 1
            ? parentDir
            : Path.Combine(parentDir, GetArchiveBaseFolderName(archivePath));

        ExtractAll(archivePath, destinationDir, progress, ct, workingPwd, encodingCodePage);

        if (SettingsService.Current.DeleteArchiveAfterExtract && File.Exists(archivePath))
        {
            try { DiskAnalyzerService.MoveToRecycleBin(archivePath); } catch { }
        }

        return destinationDir;
    }

    public static string ExtractToNamedFolder(
        string archivePath,
        IProgress<TaskProgressInfo>? progress = null,
        CancellationToken ct = default,
        string? password = null)
    {
        string parentDir = Path.GetDirectoryName(archivePath) ?? Environment.CurrentDirectory;
        string destDir = Path.Combine(parentDir, GetArchiveBaseFolderName(archivePath));
        ExtractAll(archivePath, destDir, progress, ct, password);

        if (SettingsService.Current.DeleteArchiveAfterExtract && File.Exists(archivePath))
        {
            try { DiskAnalyzerService.MoveToRecycleBin(archivePath); } catch { }
        }

        return destDir;
    }

    public static void ExtractAll(
        string archivePath,
        string destinationDir,
        IProgress<TaskProgressInfo>? progress = null,
        CancellationToken ct = default,
        string? password = null,
        int? encodingCodePage = null)
    {
        string? workingPwd = password ?? ResolveWorkingPassword(archivePath);
        Directory.CreateDirectory(destinationDir);
        using var archive = OpenWithPassword(archivePath, workingPwd, encodingCodePage);
        var fileEntries = archive.Entries.Where(e => !e.IsDirectory).ToList();

        long requiredBytes = fileEntries.Sum(e => Math.Max(0, e.Size));
        FlowScheduler.EnsureEnoughDiskSpace(destinationDir, requiredBytes);

        int total = Math.Max(1, fileEntries.Count);
        int done = 0;

        var options = new ExtractionOptions { ExtractFullPath = true, Overwrite = true };
        foreach (var entry in fileEntries)
        {
            ct.ThrowIfCancellationRequested();
            string relKey = (entry.Key ?? string.Empty).Replace('\\', '/').TrimStart('/');
            if (!string.IsNullOrEmpty(relKey))
                FlowScheduler.EnsurePathInsideRoot(destinationDir, Path.Combine(destinationDir, relKey));

            string name = Path.GetFileName(relKey);
            progress?.Report(new TaskProgressInfo(done * 100 / total, name));
            entry.WriteToDirectory(destinationDir, options);
            done++;
            progress?.Report(new TaskProgressInfo(done * 100 / total, name));
        }
    }

    public static void ExtractSelected(string archivePath, IEnumerable<string> keys, string destinationDir, string? password = null, CancellationToken ct = default, int? encodingCodePage = null)
    {
        string? workingPwd = password ?? ResolveWorkingPassword(archivePath);
        Directory.CreateDirectory(destinationDir);
        var keyList = keys.Select(k => k.Trim('/')).ToList();
        using var archive = OpenWithPassword(archivePath, workingPwd, encodingCodePage);
        var options = new ExtractionOptions { ExtractFullPath = true, Overwrite = true };

        var matchedEntries = archive.Entries.Where(e =>
        {
            if (e.IsDirectory) return false;
            string normalized = (e.Key ?? string.Empty).Replace('\\', '/').Trim('/');
            return keyList.Any(k =>
                string.Equals(normalized, k, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(k + "/", StringComparison.OrdinalIgnoreCase));
        }).ToList();

        FlowScheduler.EnsureEnoughDiskSpace(destinationDir, matchedEntries.Sum(e => Math.Max(0, e.Size)));

        foreach (var entry in matchedEntries)
        {
            ct.ThrowIfCancellationRequested();
            string normalized = (entry.Key ?? string.Empty).Replace('\\', '/').TrimStart('/');
            if (!string.IsNullOrEmpty(normalized))
                FlowScheduler.EnsurePathInsideRoot(destinationDir, Path.Combine(destinationDir, normalized));
            entry.WriteToDirectory(destinationDir, options);
        }
    }

    public static void CreateZipFromPaths(
        IEnumerable<string> sourcePaths,
        string outputZipPath,
        IProgress<TaskProgressInfo>? progress = null,
        CancellationToken ct = default,
        string? password = null,
        int compressionLevel = 6)
    {
        var filesToPack = new List<(string FullPath, string EntryName)>();
        foreach (var path in sourcePaths)
        {
            if (File.Exists(path))
            {
                filesToPack.Add((path, Path.GetFileName(path)));
            }
            else if (Directory.Exists(path))
            {
                string rootName = new DirectoryInfo(path).Name;
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(path, file);
                    string entryName = Path.Combine(rootName, rel).Replace('\\', '/');
                    filesToPack.Add((file, entryName));
                }
            }
        }

        if (File.Exists(outputZipPath))
            File.Delete(outputZipPath);

        int total = Math.Max(1, filesToPack.Count);
        int done = 0;

        // If password is provided, create AES-256 encrypted ZIP using bundled SharpZipLib (zero extra dependencies!)
        if (!string.IsNullOrEmpty(password))
        {
            using var fsOut = File.Create(outputZipPath);
            using var zipStream = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(fsOut);
            zipStream.SetLevel(Math.Clamp(compressionLevel, 0, 9));
            zipStream.Password = password;

            byte[] buffer = new byte[128 * 1024];
            foreach (var (fullPath, entryName) in filesToPack)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new TaskProgressInfo(done * 100 / total, Path.GetFileName(fullPath)));
                var fi = new FileInfo(fullPath);
                var entry = new ICSharpCode.SharpZipLib.Zip.ZipEntry(entryName)
                {
                    DateTime = fi.LastWriteTime,
                    Size = fi.Length,
                    AESKeySize = 256,
                    IsUnicodeText = true
                };
                zipStream.PutNextEntry(entry);
                using (var fsIn = File.OpenRead(fullPath))
                {
                    int read;
                    while ((read = fsIn.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        zipStream.Write(buffer, 0, read);
                    }
                }
                zipStream.CloseEntry();
                done++;
                progress?.Report(new TaskProgressInfo(done * 100 / total, Path.GetFileName(fullPath)));
            }
            zipStream.Finish();
            return;
        }

        var level = compressionLevel <= 0 ? CompressionLevel.NoCompression
                  : compressionLevel >= 9 ? CompressionLevel.SmallestSize
                  : CompressionLevel.Optimal;

        using var zip = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);
        foreach (var (fullPath, entryName) in filesToPack)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new TaskProgressInfo(done * 100 / total, Path.GetFileName(fullPath)));
            zip.CreateEntryFromFile(fullPath, entryName, level);
            done++;
            progress?.Report(new TaskProgressInfo(done * 100 / total, Path.GetFileName(fullPath)));
        }
    }
}
