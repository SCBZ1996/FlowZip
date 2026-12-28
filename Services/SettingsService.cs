using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace FlowZip.Services;

public class AppSettings
{
    public List<string> SavedPasswords { get; set; } = new() { "123456", "888888", "000000" };
    public List<string> CommunityPasswords { get; set; } = new() { "666666", "12345678", "www.ghxi.com", "www.aihao.cc", "52pojie" };
    public List<string> CustomPasswordUrls { get; set; } = new();
    public Dictionary<string, int> PasswordHitCounts { get; set; } = new(StringComparer.Ordinal);
    public List<string> RecentFiles { get; set; } = new();
    public Dictionary<string, string> FileTags { get; set; } = new(StringComparer.OrdinalIgnoreCase); // path -> tag label
    public Dictionary<string, int> ReadingProgress { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool DeleteArchiveAfterExtract { get; set; }
    public string FfmpegPath { get; set; } = string.Empty;

    // Granular Context Menu Toggles (user can disable any category in Settings)
    public bool ContextMenuEnabled { get; set; } = true;
    public bool ContextMenuArchives { get; set; } = true;
    public bool ContextMenuImages { get; set; } = true;
    public bool ContextMenuMedia { get; set; } = true;
    public bool ContextMenuGeneral { get; set; } = true;

    // Auto-update preference
    public bool AutoCheckUpdates { get; set; } = true;
    public string IgnoredUpdateVersion { get; set; } = string.Empty;

    // Holiday Liquid Glass Skin, Interface Language & Option B Modern WebConsole
    public bool AutoHolidaySkin { get; set; } = true;
    public bool ShowSkinDecorations { get; set; } = true;
    public string SelectedSkinId { get; set; } = "default";
    public string Language { get; set; } = "auto";
    public bool UseModernWebConsole { get; set; } = true;
    public string ConsoleColorMode { get; set; } = "dark"; // "dark" | "light"
    public int ConsoleZoomPercent { get; set; } = 100; // 90..125 (DeskCabin-style WebConsole zoom)

    // Persistent Main Window Bounds (auto-reset if off-screen / clipped / invalid)
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    // Tab Session Persistence (default ON: remembers & restores last opened tabs)
    public bool RestoreLastTabs { get; set; } = true;
    public List<SavedTabState> LastOpenTabs { get; set; } = new();
    public int LastActiveTabIndex { get; set; } = 0;

    // Module Operation Histories (Beyond Compare style recent sessions & frequent directories)
    public List<DiffHistoryItem> RecentDiffSessions { get; set; } = new();
    public List<string> RecentLanDirs { get; set; } = new();
    public List<string> RecentCleanerDirs { get; set; } = new();
}

public record SavedTabState(string Kind, string Target);

public record DiffHistoryItem(string Mode, string LeftPath, string RightPath, string DisplayLabel, string Timestamp)
{
    public override string ToString() => DisplayLabel;
}

public static class SettingsService
{
    private static readonly string ConfigDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip");
    private static readonly string ConfigFile = Path.Combine(ConfigDir, "settings.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly object SaveLock = new();
    private static System.Threading.Timer? _debounceTimer;
    private static bool _hasPendingSave;

    private static AppSettings? _current;

    public static AppSettings Current
    {
        get
        {
            if (_current == null) Load();
            return _current!;
        }
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(ConfigFile))
            {
                string json = File.ReadAllText(ConfigFile);
                _current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                SyncContextMenuFlagsToRegistry();
                return;
            }
        }
        catch { }
        _current = new AppSettings();
        SyncContextMenuFlagsToRegistry();
    }

    public static void Save()
    {
        lock (SaveLock)
        {
            _hasPendingSave = false;
            try
            {
                Directory.CreateDirectory(ConfigDir);
                string json = JsonSerializer.Serialize(Current, JsonOpts);
                FlowScheduler.AtomicWriteFile(ConfigFile, tmp => File.WriteAllText(tmp, json));
                SyncContextMenuFlagsToRegistry();
            }
            catch { }
        }
    }

    public static void SaveDebounced(int delayMs = 600)
    {
        lock (SaveLock)
        {
            _hasPendingSave = true;
            _debounceTimer ??= new System.Threading.Timer(_ =>
            {
                if (_hasPendingSave) Save();
            }, null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(delayMs, Timeout.Infinite);
        }
    }

    public static void FlushPendingSave()
    {
        if (_hasPendingSave) Save();
    }

    /// <summary>
    /// Syncs context menu toggle flags to HKCU\Software\FlowZip\ContextMenu so the C++ Win11 Shell Extension reads them instantaneously.
    /// </summary>
    public static void SyncContextMenuFlagsToRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\FlowZip\ContextMenu");
            key.SetValue("Enabled", Current.ContextMenuEnabled ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("Archives", Current.ContextMenuArchives ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("Images", Current.ContextMenuImages ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("Media", Current.ContextMenuMedia ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("General", Current.ContextMenuGeneral ? 1 : 0, RegistryValueKind.DWord);
        }
        catch { }
    }

    public static void AddRecentFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Current.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Current.RecentFiles.Insert(0, path);
        if (Current.RecentFiles.Count > 15)
            Current.RecentFiles.RemoveRange(15, Current.RecentFiles.Count - 15);
        Save();
    }

    public static void AddPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password)) return;
        if (!Current.SavedPasswords.Contains(password))
        {
            Current.SavedPasswords.Insert(0, password);
            Save();
        }
    }

    public static void RemovePassword(string password)
    {
        if (Current.SavedPasswords.Remove(password))
            Save();
    }

    public static void SaveReadingIndex(string bookKey, int index)
    {
        if (string.IsNullOrWhiteSpace(bookKey)) return;
        Current.ReadingProgress[bookKey] = index;
        if (Current.ReadingProgress.Count > 200)
        {
            var firstKey = Current.ReadingProgress.Keys.First();
            Current.ReadingProgress.Remove(firstKey);
        }
        SaveDebounced();
    }

    public static int GetReadingIndex(string bookKey) =>
        Current.ReadingProgress.TryGetValue(bookKey, out int idx) ? idx : 0;

    public static void AddDiffHistory(string mode, string leftPath, string rightPath)
    {
        if (string.IsNullOrWhiteSpace(leftPath) || string.IsNullOrWhiteSpace(rightPath)) return;
        string badge = mode switch
        {
            "table" => "📊 表格",
            "folder" => "📁 目录",
            "hex" => "🔢 Hex",
            _ => "📄 文本"
        };
        string lName = Path.GetFileName(leftPath.TrimEnd('\\', '/'));
        string rName = Path.GetFileName(rightPath.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(lName)) lName = leftPath;
        if (string.IsNullOrEmpty(rName)) rName = rightPath;
        string ts = DateTime.Now.ToString("MM-dd HH:mm");
        string label = $"[{badge}] {lName} ⇄ {rName} ({ts})";

        Current.RecentDiffSessions.RemoveAll(x =>
            string.Equals(x.Mode, mode, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.LeftPath, leftPath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.RightPath, rightPath, StringComparison.OrdinalIgnoreCase));
        Current.RecentDiffSessions.Insert(0, new DiffHistoryItem(mode, leftPath, rightPath, label, ts));
        if (Current.RecentDiffSessions.Count > 20)
            Current.RecentDiffSessions.RemoveRange(20, Current.RecentDiffSessions.Count - 20);
        SaveDebounced(300);
    }

    public static void ClearDiffHistory()
    {
        Current.RecentDiffSessions.Clear();
        Save();
    }

    public static void AddLanDirHistory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        Current.RecentLanDirs.RemoveAll(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase));
        Current.RecentLanDirs.Insert(0, dir);
        if (Current.RecentLanDirs.Count > 10)
            Current.RecentLanDirs.RemoveRange(10, Current.RecentLanDirs.Count - 10);
        SaveDebounced(300);
    }

    public static void AddCleanerDirHistory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        Current.RecentCleanerDirs.RemoveAll(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase));
        Current.RecentCleanerDirs.Insert(0, dir);
        if (Current.RecentCleanerDirs.Count > 10)
            Current.RecentCleanerDirs.RemoveRange(10, Current.RecentCleanerDirs.Count - 10);
        SaveDebounced(300);
    }

    public static string? ResolveFfmpegPath()
    {
        if (!string.IsNullOrWhiteSpace(Current.FfmpegPath) && File.Exists(Current.FfmpegPath))
            return Current.FfmpegPath;

        string local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local)) return local;

        string? envPath = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(envPath))
        {
            foreach (string dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}
