using System.IO;
using System.Security.Cryptography;
using FlowZip.Models;

namespace FlowZip.Services;

public class DuplicateFileItem
{
    public string GroupHash { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public string SizeText => FileEntryItem.FormatBytes(Size);
    public bool IsSelected { get; set; }
}

public class LargeFileItem
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public string SizeText => FileEntryItem.FormatBytes(Size);
    public string ModifiedText { get; set; } = string.Empty;
}

public class SimilarImageItem
{
    public string GroupLabel { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string ResolutionText { get; set; } = string.Empty;
    public string SizeText { get; set; } = string.Empty;
    public string SimilarityText { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsSelected { get; set; }
}

public class DiskScanReport
{
    public List<DuplicateFileItem> Duplicates { get; set; } = new();
    public List<LargeFileItem> LargestFiles { get; set; } = new();
    public List<string> EmptyFolders { get; set; } = new();
    public int TotalFilesScanned { get; set; }
    public long TotalBytesScanned { get; set; }
    public long ReclaimableDuplicateBytes { get; set; }
}

public static class DiskAnalyzerService
{
    public static DiskScanReport ScanDirectory(string rootDir, IProgress<string>? status = null, CancellationToken ct = default)
    {
        var report = new DiskScanReport();
        var bySize = new Dictionary<long, List<FileInfo>>();
        var allFiles = new List<FileInfo>();

        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = stack.Pop();

            string[] subDirs;
            string[] files;
            try
            {
                subDirs = Directory.GetDirectories(dir);
                files = Directory.GetFiles(dir);
            }
            catch
            {
                continue;
            }

            if (subDirs.Length == 0 && files.Length == 0 && !string.Equals(dir, rootDir, StringComparison.OrdinalIgnoreCase))
            {
                report.EmptyFolders.Add(dir);
                continue;
            }

            foreach (string sub in subDirs)
            {
                try
                {
                    // Skip Windows junctions / symlinks to prevent infinite recursion or duplicate counting
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    stack.Push(sub);
                }
                catch { }
            }

            foreach (string f in files)
            {
                try
                {
                    var fi = new FileInfo(f);
                    allFiles.Add(fi);
                    report.TotalFilesScanned++;
                    report.TotalBytesScanned += fi.Length;

                    if (fi.Length > 0)
                    {
                        if (!bySize.TryGetValue(fi.Length, out var bucket))
                        {
                            bucket = new List<FileInfo>();
                            bySize[fi.Length] = bucket;
                        }
                        bucket.Add(fi);
                    }
                }
                catch { }
            }

            if (report.TotalFilesScanned % 200 == 0)
                status?.Report($"已扫描 {report.TotalFilesScanned} 个文件...");
        }

        // Largest Top 100
        report.LargestFiles = allFiles
            .OrderByDescending(f => f.Length)
            .Take(100)
            .Select(f => new LargeFileItem
            {
                Name = f.Name,
                FullPath = f.FullName,
                Size = f.Length,
                ModifiedText = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm")
            })
            .ToList();

        // 3-Stage Duplicate Detection: Size -> 4KB Quick Hash -> Full SHA256
        status?.Report("正在比对潜在重复文件...");
        var candidateBuckets = bySize.Values.Where(b => b.Count > 1).ToList();
        foreach (var bucket in candidateBuckets)
        {
            ct.ThrowIfCancellationRequested();
            var byPrefix = new Dictionary<string, List<FileInfo>>();
            foreach (var fi in bucket)
            {
                string? quick = ComputeQuickPrefixHash(fi.FullName);
                if (quick == null) continue;
                if (!byPrefix.TryGetValue(quick, out var qList))
                {
                    qList = new List<FileInfo>();
                    byPrefix[quick] = qList;
                }
                qList.Add(fi);
            }

            foreach (var qBucket in byPrefix.Values.Where(b => b.Count > 1))
            {
                var byFull = new Dictionary<string, List<FileInfo>>();
                foreach (var fi in qBucket)
                {
                    ct.ThrowIfCancellationRequested();
                    string? full = ComputeFullSha256(fi.FullName);
                    if (full == null) continue;
                    if (!byFull.TryGetValue(full, out var fList))
                    {
                        fList = new List<FileInfo>();
                        byFull[full] = fList;
                    }
                    fList.Add(fi);
                }

                foreach (var kv in byFull.Where(kv => kv.Value.Count > 1))
                {
                    string shortHash = kv.Key[..10];
                    bool first = true;
                    foreach (var fi in kv.Value.OrderBy(f => f.FullName.Length))
                    {
                        report.Duplicates.Add(new DuplicateFileItem
                        {
                            GroupHash = shortHash,
                            Name = fi.Name,
                            FullPath = fi.FullName,
                            Size = fi.Length,
                            IsSelected = !first // Auto-select extra copies, keep original unchecked
                        });
                        if (!first)
                            report.ReclaimableDuplicateBytes += fi.Length;
                        first = false;
                    }
                }
            }
        }

        return report;
    }

    private static string? ComputeQuickPrefixHash(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] buf = new byte[Math.Min(4096, fs.Length)];
            int read = fs.Read(buf, 0, buf.Length);
            return Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, read)));
        }
        catch { return null; }
    }

    private static string? ComputeFullSha256(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(fs));
        }
        catch { return null; }
    }

    public static List<SimilarImageItem> FindSimilarImages(
        string rootDir,
        int maxHammingDistance = 8,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var imgPaths = new List<string>();
        var stack = new Stack<string>();
        stack.Push(rootDir);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = stack.Pop();
            try
            {
                foreach (string sub in Directory.EnumerateDirectories(dir))
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    stack.Push(sub);
                }
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    if (FileClassifier.IsImage(f)) imgPaths.Add(f);
                }
            }
            catch { }
        }

        var hashed = new System.Collections.Concurrent.ConcurrentBag<(string Path, ulong Hash, int W, int H, long Size)>();
        int done = 0;
        Parallel.ForEach(imgPaths, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2), CancellationToken = ct }, path =>
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Length == 0 || fi.Length > 80L * 1024 * 1024) return;
                using var img = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.L8>(path);
                int origW = img.Width, origH = img.Height;
                SixLabors.ImageSharp.Processing.ProcessingExtensions.Mutate(img, ctx =>
                    SixLabors.ImageSharp.Processing.ResizeExtensions.Resize(ctx, 9, 8));
                ulong hash = 0;
                int bit = 0;
                for (int y = 0; y < 8; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        if (img[x, y].PackedValue < img[x + 1, y].PackedValue)
                            hash |= (1UL << bit);
                        bit++;
                    }
                }
                hashed.Add((path, hash, origW, origH, fi.Length));
            }
            catch { }
            int c = Interlocked.Increment(ref done);
            if (c % 25 == 0) progress?.Report($"正在计算图片感知指纹：{c}/{imgPaths.Count}...");
        });

        var items = hashed.OrderByDescending(x => (long)x.W * x.H).ThenByDescending(x => x.Size).ToList();
        var visited = new bool[items.Count];
        var result = new List<SimilarImageItem>();
        int groupIdx = 0;

        for (int i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (visited[i]) continue;
            var group = new List<(int Idx, int Dist)> { (i, 0) };
            for (int j = i + 1; j < items.Count; j++)
            {
                if (visited[j]) continue;
                int dist = System.Numerics.BitOperations.PopCount(items[i].Hash ^ items[j].Hash);
                if (dist <= maxHammingDistance)
                {
                    visited[j] = true;
                    group.Add((j, dist));
                }
            }
            if (group.Count > 1)
            {
                visited[i] = true;
                groupIdx++;
                string gLabel = $"相似组 #{groupIdx}";
                bool first = true;
                foreach (var (idx, dist) in group)
                {
                    var it = items[idx];
                    double sim = Math.Max(0, (64 - dist) * 100.0 / 64.0);
                    result.Add(new SimilarImageItem
                    {
                        GroupLabel = gLabel,
                        Name = Path.GetFileName(it.Path),
                        FullPath = it.Path,
                        ResolutionText = $"{it.W}×{it.H}",
                        SizeText = FileEntryItem.FormatBytes(it.Size),
                        SimilarityText = first ? "原图 (保留)" : $"{sim:F0}% 相似",
                        SizeBytes = it.Size,
                        IsSelected = !first
                    });
                    first = false;
                }
            }
        }
        return result;
    }

    public static void MoveToRecycleBin(string path)
    {
        if (File.Exists(path))
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        else if (Directory.Exists(path))
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
    }
}
