using System.Diagnostics;
using System.IO;

namespace FlowZip.Services;

/// <summary>
/// Four-lane priority task scheduler & fault-tolerance toolkit:
/// - Interactive (2): UI-critical image decoding, directory listing, file previews (Latest-Wins via CancellationToken)
/// - Prefetch (1): Background next-page image preloading, yields automatically when Interactive is active
/// - DiskIO (2): Extraction, hashing, splitting, disk scanning, streaming encryption (prevents disk thrashing)
/// - HeavyCompute (1): FFmpeg transcoding, batch image processing, large diffs (BelowNormal priority)
/// </summary>
public static class FlowScheduler
{
    private static readonly SemaphoreSlim InteractiveLane = new(2, 2);
    private static readonly SemaphoreSlim PrefetchLane = new(1, 1);
    private static readonly SemaphoreSlim DiskIoLane = new(2, 2);
    private static readonly SemaphoreSlim HeavyComputeLane = new(1, 1);

    private static int _interactiveActiveCount;

    public static int RecommendedFfmpegThreads => Math.Max(1, Environment.ProcessorCount / 2);

    public static Task<T> RunInteractiveAsync<T>(Func<T> work, CancellationToken ct = default)
        => RunInLaneAsync(InteractiveLane, work, isInteractive: true, ct);

    public static Task RunInteractiveAsync(Action work, CancellationToken ct = default)
        => RunInLaneAsync(InteractiveLane, () => { work(); return true; }, isInteractive: true, ct);

    public static async Task RunPrefetchAsync(Action work, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested || Volatile.Read(ref _interactiveActiveCount) > 0)
            return;

        if (!await PrefetchLane.WaitAsync(0, ct).ConfigureAwait(false))
            return; // Skip prefetch if another prefetch is already running

        try
        {
            await Task.Run(() =>
            {
                if (ct.IsCancellationRequested || Volatile.Read(ref _interactiveActiveCount) > 0)
                    return;
                work();
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            PrefetchLane.Release();
        }
    }

    public static Task<T> RunDiskIoAsync<T>(Func<T> work, CancellationToken ct = default)
        => RunInLaneAsync(DiskIoLane, work, isInteractive: false, ct);

    public static Task RunDiskIoAsync(Action work, CancellationToken ct = default)
        => RunInLaneAsync(DiskIoLane, () => { work(); return true; }, isInteractive: false, ct);

    public static Task<T> RunHeavyComputeAsync<T>(Func<T> work, CancellationToken ct = default)
        => RunInLaneAsync(HeavyComputeLane, work, isInteractive: false, ct);

    public static Task RunHeavyComputeAsync(Action work, CancellationToken ct = default)
        => RunInLaneAsync(HeavyComputeLane, () => { work(); return true; }, isInteractive: false, ct);

    public static async Task<T> RunHeavyComputeAsync<T>(Func<Task<T>> asyncWork, CancellationToken ct = default)
    {
        await HeavyComputeLane.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            return await asyncWork().ConfigureAwait(false);
        }
        finally
        {
            HeavyComputeLane.Release();
        }
    }

    private static async Task<T> RunInLaneAsync<T>(SemaphoreSlim lane, Func<T> work, bool isInteractive, CancellationToken ct)
    {
        if (isInteractive) Interlocked.Increment(ref _interactiveActiveCount);
        await lane.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                return work();
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            lane.Release();
            if (isInteractive) Interlocked.Decrement(ref _interactiveActiveCount);
        }
    }

    /// <summary>
    /// Lowers external tool (e.g. FFmpeg) priority so UI and video playback stay silky smooth.
    /// </summary>
    public static void ConfigureBackgroundProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch { }
    }

    /// <summary>
    /// Pre-checks available free space on target drive before large extractions/writes.
    /// </summary>
    public static void EnsureEnoughDiskSpace(string targetPath, long requiredBytes)
    {
        if (requiredBytes <= 0) return;
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(targetPath));
            if (string.IsNullOrEmpty(root)) return;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return;
            long margin = 32L * 1024 * 1024; // 32 MB safety cushion
            if (drive.AvailableFreeSpace < requiredBytes + margin)
            {
                throw new IOException(
                    $"目标磁盘 ({drive.Name.TrimEnd('\\')}) 剩余空间不足！需要约 {Models.FileEntryItem.FormatBytes(requiredBytes)}，当前仅剩 {Models.FileEntryItem.FormatBytes(drive.AvailableFreeSpace)}。");
            }
        }
        catch (IOException) { throw; }
        catch { }
    }

    /// <summary>
    /// Zip-Slip path traversal guard: ensures extracted destination stays strictly inside rootDir.
    /// </summary>
    public static string EnsurePathInsideRoot(string rootDir, string candidatePath)
    {
        string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string fullDest = Path.GetFullPath(candidatePath);
        if (!fullDest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"安全拦截：检测到压缩包路径穿越风险 ({candidatePath})！");
        return fullDest;
    }

    /// <summary>
    /// Atomic write helper: writes to .flowzip_tmp first, atomically replaces finalPath on success,
    /// and cleans up partial output on failure or cancellation.
    /// </summary>
    public static void AtomicWriteFile(string finalPath, Action<string> writeToTempPath)
    {
        string dir = Path.GetDirectoryName(finalPath) ?? Environment.CurrentDirectory;
        Directory.CreateDirectory(dir);
        string tmpPath = $"{finalPath}.{Guid.NewGuid():N}.flowzip_tmp";
        try
        {
            writeToTempPath(tmpPath);
            File.Move(tmpPath, finalPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    /// <summary>
    /// LRU cache pruner: keeps preview cache strictly under maxBytes (default 200 MB).
    /// </summary>
    public static void PrunePreviewCache(string cacheRoot, long maxBytes = 200L * 1024 * 1024)
    {
        try
        {
            if (!Directory.Exists(cacheRoot)) return;
            var files = Directory.EnumerateFiles(cacheRoot, "*", SearchOption.AllDirectories)
                .Select(p => { try { return new FileInfo(p); } catch { return null; } })
                .Where(fi => fi != null && fi.Exists)
                .Cast<FileInfo>()
                .OrderBy(fi => fi.LastAccessTimeUtc)
                .ToList();

            long total = files.Sum(f => f.Length);
            if (total <= maxBytes) return;

            long target = (long)(maxBytes * 0.7);
            foreach (var fi in files)
            {
                if (total <= target) break;
                try
                {
                    long len = fi.Length;
                    fi.Delete();
                    total -= len;
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Retries transient IO lock errors with brief exponential backoff.
    /// </summary>
    public static T WithIoRetry<T>(Func<T> action, int maxRetries = 2)
    {
        int attempt = 0;
        while (true)
        {
            try
            {
                return action();
            }
            catch (IOException) when (attempt < maxRetries)
            {
                attempt++;
                Thread.Sleep(60 * attempt);
            }
        }
    }

    /// <summary>
    /// Writes non-fatal or crash diagnostics to %LocalAppData%\FlowZip\logs\crash.log.
    /// </summary>
    public static void LogCrash(string source, Exception? ex)
    {
        if (ex == null) return;
        try
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip", "logs");
            Directory.CreateDirectory(logDir);
            string logFile = Path.Combine(logDir, "crash.log");
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n\n";
            File.AppendAllText(logFile, entry);
        }
        catch { }
    }
}
