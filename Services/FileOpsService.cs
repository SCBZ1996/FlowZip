using System.IO;
using System.Text;
using System.Text.Json;

namespace FlowZip.Services;

public class OrganizePlanItem
{
    public string SourcePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string TargetCategory { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
}

/// <summary>
/// Pure-C# zero-dependency file utility engine:
/// - Streaming 1MB-buffer large file Split & Join (default 95MB for Lanzou Cloud)
/// - Magic-byte real format detector & extension fixer
/// - Nested folder flatten extractor
/// - Markdown directory tree exporter
/// - Smart folder organizer (with dangerous-path guard, Dry Run & Undo)
/// - CSV <-> JSON, Multi-CSV merge, Batch GBK -> UTF-8
/// </summary>
public static class FileOpsService
{
    static FileOpsService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    // ==================== 1. Streaming Large File Split & Join ====================
    public static int SplitFile(string inputPath, int chunkSizeMb, string outputDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outputDir);
        FlowScheduler.EnsureEnoughDiskSpace(outputDir, new FileInfo(inputPath).Length);
        long chunkBytes = Math.Max(1, chunkSizeMb) * 1024L * 1024L;
        string baseName = Path.GetFileName(inputPath);
        byte[] buffer = new byte[1024 * 1024]; // 1MB streaming buffer (zero OOM risk)

        using var src = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        int partIdx = 1;
        while (src.Position < src.Length)
        {
            ct.ThrowIfCancellationRequested();
            string partPath = Path.Combine(outputDir, $"{baseName}.part{partIdx:D3}");
            using var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None);
            long written = 0;
            while (written < chunkBytes)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(buffer.Length, chunkBytes - written);
                int read = src.Read(buffer, 0, toRead);
                if (read <= 0) break;
                dst.Write(buffer, 0, read);
                written += read;
            }
            partIdx++;
        }
        return partIdx - 1;
    }

    public static string JoinSplitFiles(string firstPartPath, string outputDir, CancellationToken ct = default)
    {
        string dir = Path.GetDirectoryName(firstPartPath) ?? Environment.CurrentDirectory;
        string fileName = Path.GetFileName(firstPartPath);
        int dotPart = fileName.LastIndexOf(".part", StringComparison.OrdinalIgnoreCase);
        if (dotPart <= 0) throw new ArgumentException("请选择以 .part001 结尾的分卷文件。");

        string origName = fileName[..dotPart];
        var parts = Directory.EnumerateFiles(dir, $"{origName}.part*")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (parts.Count == 0) throw new FileNotFoundException("未找到分卷文件。");

        Directory.CreateDirectory(outputDir);
        FlowScheduler.EnsureEnoughDiskSpace(outputDir, parts.Sum(p => new FileInfo(p).Length));
        string outPath = Path.Combine(outputDir, origName);
        if (File.Exists(outPath))
            outPath = Path.Combine(outputDir, $"{Path.GetFileNameWithoutExtension(origName)}_joined{Path.GetExtension(origName)}");

        FlowScheduler.AtomicWriteFile(outPath, tmpPath =>
        {
            byte[] buffer = new byte[1024 * 1024];
            using var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None);
            foreach (string part in parts)
            {
                ct.ThrowIfCancellationRequested();
                using var src = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read);
                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buffer, 0, read);
                }
            }
        });
        return outPath;
    }

    // ==================== 2. File Magic Bytes Detector ====================
    public static (string DetectedExt, string Description)? DetectRealFileType(string filePath)
    {
        byte[] h = new byte[32];
        int n;
        using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            n = fs.Read(h, 0, h.Length);
        if (n < 4) return null;

        bool Match(int offset, params byte[] sig)
        {
            if (offset + sig.Length > n) return false;
            for (int i = 0; i < sig.Length; i++) if (h[offset + i] != sig[i]) return false;
            return true;
        }

        if (Match(0, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return (".png", "PNG 图片");
        if (Match(0, 0xFF, 0xD8, 0xFF)) return (".jpg", "JPEG 图片");
        if (Match(0, 0x47, 0x49, 0x46, 0x38)) return (".gif", "GIF 动图");
        if (Match(0, 0x42, 0x4D)) return (".bmp", "BMP 位图");
        if (Match(0, 0x52, 0x49, 0x46, 0x46) && Match(8, 0x57, 0x45, 0x42, 0x50)) return (".webp", "WebP 图片");
        if (Match(0, 0x25, 0x50, 0x44, 0x46)) return (".pdf", "PDF 文档");
        if (Match(0, 0x50, 0x4B, 0x03, 0x04)) return (".zip", "ZIP 压缩包 / Office文档");
        if (Match(0, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return (".7z", "7-Zip 压缩包");
        if (Match(0, 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07)) return (".rar", "RAR 压缩包");
        if (Match(0, 0x1F, 0x8B)) return (".gz", "GZIP 压缩包");
        if (Match(4, 0x66, 0x74, 0x79, 0x70)) return (".mp4", "MP4 / M4V 视频");
        if (Match(0, 0x1A, 0x45, 0xDF, 0xA3)) return (".mkv", "MKV / WebM 视频");
        if (Match(0, 0x49, 0x44, 0x33) || Match(0, 0xFF, 0xFB)) return (".mp3", "MP3 音频");
        if (Match(0, 0x66, 0x4C, 0x61, 0x43)) return (".flac", "FLAC 无损音频");
        if (Match(0, 0x52, 0x49, 0x46, 0x46) && Match(8, 0x57, 0x41, 0x56, 0x45)) return (".wav", "WAV 音频");
        if (Match(0, 0x4D, 0x5A)) return (".exe", "Windows 可执行文件");
        if (Match(0, 0x46, 0x5A, 0x45, 0x31)) return (".fze", "顺压 AES-256 加密文件");
        return null;
    }

    // ==================== 3. Dangerous Path Guard + Flatten + Tree Export ====================
    public static void EnsureSafeDirectory(string dirPath)
    {
        string full = Path.GetFullPath(dirPath).TrimEnd('\\');
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');

        if (full.Length <= 3 ||
            full.StartsWith(winDir, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(pf, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(pf86, StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(Path.Combine(full, ".git")))
        {
            throw new InvalidOperationException("安全护栏已拦截：禁止对磁盘根目录、系统目录或 Git 代码仓库执行批量整理/平铺操作！");
        }
    }

    public static int FlattenFolder(string rootDir)
    {
        EnsureSafeDirectory(rootDir);
        int moved = 0;
        var subFiles = Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetDirectoryName(f), rootDir, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (string f in subFiles)
        {
            string dest = Path.Combine(rootDir, Path.GetFileName(f));
            int i = 1;
            while (File.Exists(dest))
                dest = Path.Combine(rootDir, $"{Path.GetFileNameWithoutExtension(f)}_{i++}{Path.GetExtension(f)}");
            File.Move(f, dest);
            moved++;
        }

        // Remove empty leftover subdirectories
        foreach (string sub in Directory.EnumerateDirectories(rootDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    Directory.Delete(sub);
            }
            catch { }
        }
        return moved;
    }

    public static string ExportDirectoryTreeMarkdown(string rootDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# 📁 {Path.GetFileName(rootDir.TrimEnd('\\'))}");
        sb.AppendLine("```text");
        BuildTreeRecursive(rootDir, "", sb, depth: 0, maxDepth: 5);
        sb.AppendLine("```");
        return sb.ToString();
    }

    private static void BuildTreeRecursive(string dir, string indent, StringBuilder sb, int depth, int maxDepth)
    {
        if (depth > maxDepth) return;
        string[] entries;
        try { entries = Directory.GetFileSystemEntries(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(200).ToArray(); }
        catch { return; }

        for (int i = 0; i < entries.Length; i++)
        {
            bool isLast = i == entries.Length - 1;
            string marker = isLast ? "└── " : "├── ";
            string name = Path.GetFileName(entries[i]);
            bool isDir = Directory.Exists(entries[i]);
            sb.AppendLine($"{indent}{marker}{(isDir ? name + "/" : name)}");
            if (isDir)
                BuildTreeRecursive(entries[i], indent + (isLast ? "    " : "│   "), sb, depth + 1, maxDepth);
        }
    }

    // ==================== 4. Smart Folder Organizer (Dry Run + Undo) ====================
    public static List<OrganizePlanItem> BuildSmartOrganizePlan(string rootDir)
    {
        EnsureSafeDirectory(rootDir);
        var plan = new List<OrganizePlanItem>();
        foreach (string file in Directory.GetFiles(rootDir))
        {
            string name = Path.GetFileName(file);
            var kind = FileClassifier.Classify(file);
            string ext = Path.GetExtension(file).ToLowerInvariant();

            string category = ext switch
            {
                ".exe" or ".msi" or ".msix" => "软件安装包",
                ".pdf" or ".docx" or ".doc" or ".xlsx" or ".pptx" or ".epub" => "办公文档",
                _ => kind switch
                {
                    Models.FileKind.Image => "图片素材",
                    Models.FileKind.Video => "视频文件",
                    Models.FileKind.Audio => "音频音乐",
                    Models.FileKind.Archive => "压缩归档",
                    Models.FileKind.Table or Models.FileKind.Text => "文本与表格",
                    _ => "其他文件"
                }
            };

            plan.Add(new OrganizePlanItem
            {
                SourcePath = file,
                FileName = name,
                TargetCategory = category,
                DestinationPath = Path.Combine(rootDir, category, name)
            });
        }
        return plan;
    }

    public static List<(string OldPath, string NewPath)> ExecuteOrganizePlan(IEnumerable<OrganizePlanItem> plan)
    {
        var applied = new List<(string OldPath, string NewPath)>();
        foreach (var item in plan)
        {
            if (!File.Exists(item.SourcePath)) continue;
            string destDir = Path.GetDirectoryName(item.DestinationPath)!;
            Directory.CreateDirectory(destDir);
            string dest = item.DestinationPath;
            int i = 1;
            while (File.Exists(dest))
                dest = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(item.FileName)}_{i++}{Path.GetExtension(item.FileName)}");
            File.Move(item.SourcePath, dest);
            applied.Add((item.SourcePath, dest));
        }
        return applied;
    }

    // ==================== 5. Structured Data & Encoding Batch Converters ====================
    public static string ConvertCsvToJson(string csvPath, string outputJsonPath)
    {
        string[]? headers = null;
        var rows = new List<Dictionary<string, string>>();

        foreach (string line in File.ReadLines(csvPath, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (headers == null)
            {
                headers = line.Split(',').Select(h => h.Trim().Trim('"')).ToArray();
                continue;
            }
            string[] cols = line.Split(',').Select(c => c.Trim().Trim('"')).ToArray();
            var dict = new Dictionary<string, string>();
            for (int i = 0; i < headers.Length; i++)
                dict[headers[i]] = i < cols.Length ? cols[i] : string.Empty;
            rows.Add(dict);
        }

        if (headers == null || rows.Count == 0) throw new InvalidOperationException("CSV 行数不足。");
        FlowScheduler.AtomicWriteFile(outputJsonPath, tmp =>
            File.WriteAllText(tmp, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8));
        return outputJsonPath;
    }

    public static int MergeCsvFiles(IEnumerable<string> csvPaths, string outputCsvPath)
    {
        var list = csvPaths.Where(File.Exists).ToList();
        if (list.Count == 0) return 0;
        int rows = 0;
        FlowScheduler.AtomicWriteFile(outputCsvPath, tmp =>
        {
            using var sw = new StreamWriter(tmp, false, new UTF8Encoding(true));
            bool wroteHeader = false;
            foreach (string f in list)
            {
                bool isFirst = true;
                foreach (string line in File.ReadLines(f, Encoding.UTF8))
                {
                    if (isFirst)
                    {
                        isFirst = false;
                        if (!wroteHeader) { sw.WriteLine(line); wroteHeader = true; }
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(line)) { sw.WriteLine(line); rows++; }
                }
            }
        });
        return rows;
    }

    public static int BatchConvertGbkToUtf8(IEnumerable<string> filePaths)
    {
        var gbk = Encoding.GetEncoding(936);
        var utf8 = new UTF8Encoding(false);
        int count = 0;
        foreach (string p in filePaths.Where(File.Exists))
        {
            var fi = new FileInfo(p);
            if (fi.Length == 0 || fi.Length > 20L * 1024 * 1024) continue; // Guard against huge/binary files

            byte[] raw = File.ReadAllBytes(p);
            if (Array.IndexOf(raw, (byte)0) >= 0) continue; // Skip binary files containing NUL byte

            try
            {
                _ = new UTF8Encoding(false, true).GetString(raw);
            }
            catch
            {
                string text = gbk.GetString(raw);
                FlowScheduler.AtomicWriteFile(p, tmp => File.WriteAllText(tmp, text, utf8));
                count++;
            }
        }
        return count;
    }

    public static string RepackArchiveToZip(string archivePath, string outputZipPath)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"FlowZip_Repack_{Guid.NewGuid():N}");
        try
        {
            ArchiveService.ExtractAll(archivePath, tempDir);
            var topEntries = Directory.GetFileSystemEntries(tempDir);
            ArchiveService.CreateZipFromPaths(topEntries, outputZipPath);
            return outputZipPath;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }
}
