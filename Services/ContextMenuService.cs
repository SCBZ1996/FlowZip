using Microsoft.Win32;

namespace FlowZip.Services;

/// <summary>
/// Registers/Unregisters HKCU context menu (Win7/8/10 fallback) using the same 2-item adjacent layout:
/// 1) Direct top-level 1-click action (Smart Extract / Image Viewer / Video Player / View File)
/// 2) Adjacent "顺压 FlowZip 更多 >" submenu for advanced operations.
/// </summary>
public static class ContextMenuService
{
    private const string QuickPrefix = "FlowZip01_";
    private const string MoreMenuKey = "FlowZip02_More";
    private const string LegacyMenuKey = "FlowZipMenu";
    private const string LegacyArchiveMenuKeyName = "FlowZipArchiveMenu";

    private static readonly string[] ArchiveExtensions =
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cbz", ".cbr"
    };

    private const string ArchiveAppliesTo =
        "System.FileExtension:=.zip OR System.FileExtension:=.7z OR System.FileExtension:=.rar OR " +
        "System.FileExtension:=.tar OR System.FileExtension:=.gz OR System.FileExtension:=.tgz OR " +
        "System.FileExtension:=.bz2 OR System.FileExtension:=.xz OR System.FileExtension:=.cbz OR System.FileExtension:=.cbr";

    private const string ImageAppliesTo =
        "System.FileExtension:=.jpg OR System.FileExtension:=.jpeg OR System.FileExtension:=.png OR " +
        "System.FileExtension:=.bmp OR System.FileExtension:=.gif OR System.FileExtension:=.webp OR " +
        "System.FileExtension:=.ico OR System.FileExtension:=.tif OR System.FileExtension:=.tiff";

    private const string MediaAppliesTo =
        "System.FileExtension:=.mp4 OR System.FileExtension:=.mkv OR System.FileExtension:=.avi OR " +
        "System.FileExtension:=.mov OR System.FileExtension:=.wmv OR System.FileExtension:=.webm OR " +
        "System.FileExtension:=.mp3 OR System.FileExtension:=.wav OR System.FileExtension:=.flac";

    private const string NonArchiveAppliesTo = "NOT (" + ArchiveAppliesTo + ")";

    public static string CurrentExePath => Environment.ProcessPath ?? string.Empty;

    public static bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\*\shell\{MoreMenuKey}");
            return key != null;
        }
        catch { return false; }
    }

    public static void Register() => RegisterForExe(CurrentExePath);

    public static void RegisterForExe(string exe)
    {
        if (string.IsNullOrEmpty(exe))
            throw new InvalidOperationException("无法获取当前程序路径。");

        Unregister();
        var s = SettingsService.Current;
        SettingsService.SyncContextMenuFlagsToRegistry();

        if (!s.ContextMenuEnabled) return;

        // 1. Top-level 1-click direct verbs (adjacent right above "More >")
        if (s.ContextMenuArchives)
            CreateDirectVerb($@"Software\Classes\*\shell\{QuickPrefix}Archive", "⚡ 顺压 · 智能解压", $"\"{exe}\" --smart-extract \"%1\"", exe, ArchiveAppliesTo);
        if (s.ContextMenuImages)
            CreateDirectVerb($@"Software\Classes\*\shell\{QuickPrefix}Image", "🖼️ 顺压 · 看图", $"\"{exe}\" \"%1\"", exe, ImageAppliesTo);
        if (s.ContextMenuMedia)
            CreateDirectVerb($@"Software\Classes\*\shell\{QuickPrefix}Media", "🎬 顺压 · 视频播放", $"\"{exe}\" \"%1\"", exe, MediaAppliesTo);

        // 2. Adjacent "顺压 FlowZip 更多 >" submenu
        string allFilesMore = $@"Software\Classes\*\shell\{MoreMenuKey}";
        CreateParentMenu(allFilesMore, "顺压 FlowZip 更多", exe);

        if (s.ContextMenuArchives)
        {
            AddSubCommand(allFilesMore, "01_ExtractHere", "📂 解压到当前文件夹", $"\"{exe}\" --extract-here \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesMore, "02_ExtractFolder", "📁 解压到同名文件夹", $"\"{exe}\" --extract-folder \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesMore, "03_ExtractTo", "🎯 解压到指定位置...", $"\"{exe}\" --extract-to \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesMore, "04_OpenPreview", "👁 免解压直看 / 打开", $"\"{exe}\" \"%1\"", exe, ArchiveAppliesTo);
        }

        if (s.ContextMenuGeneral)
        {
            AddSubCommand(allFilesMore, "10_CompressZip", "🗜️ 快速压缩为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe, NonArchiveAppliesTo);
            AddSubCommand(allFilesMore, "11_OpenFile", "👁 在顺压中打开", $"\"{exe}\" \"%1\"", exe, NonArchiveAppliesTo);

            // Folder: 1-click compress + adjacent More
            CreateDirectVerb($@"Software\Classes\Directory\shell\{QuickPrefix}DirZip", "🗜️ 顺压 · 压缩为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe);
            string dirMore = $@"Software\Classes\Directory\shell\{MoreMenuKey}";
            CreateParentMenu(dirMore, "顺压 FlowZip 更多", exe);
            AddSubCommand(dirMore, "01_Open", "📁 用顺压浏览文件夹", $"\"{exe}\" \"%1\"", exe);
        }
    }

    public static void Unregister()
    {
        foreach (string ext in ArchiveExtensions)
            DeleteKeySafe($@"Software\Classes\SystemFileAssociations\{ext}\shell\{LegacyArchiveMenuKeyName}");

        DeleteKeySafe($@"Software\Classes\*\shell\{LegacyMenuKey}");
        DeleteKeySafe($@"Software\Classes\*\shell\{QuickPrefix}Archive");
        DeleteKeySafe($@"Software\Classes\*\shell\{QuickPrefix}Image");
        DeleteKeySafe($@"Software\Classes\*\shell\{QuickPrefix}Media");
        DeleteKeySafe($@"Software\Classes\*\shell\{MoreMenuKey}");

        DeleteKeySafe($@"Software\Classes\Directory\shell\{LegacyMenuKey}");
        DeleteKeySafe($@"Software\Classes\Directory\shell\{QuickPrefix}DirZip");
        DeleteKeySafe($@"Software\Classes\Directory\shell\{MoreMenuKey}");
    }

    private static void CreateDirectVerb(string regPath, string label, string commandLine, string exePath, string? appliesTo = null)
    {
        using var item = Registry.CurrentUser.CreateSubKey(regPath);
        item.SetValue("MUIVerb", label);
        item.SetValue("Icon", $"\"{exePath}\",0");
        if (!string.IsNullOrEmpty(appliesTo))
            item.SetValue("AppliesTo", appliesTo);
        using var cmd = item.CreateSubKey("command");
        cmd.SetValue(string.Empty, commandLine);
    }

    private static void CreateParentMenu(string regPath, string label, string exePath)
    {
        using var parent = Registry.CurrentUser.CreateSubKey(regPath);
        parent.SetValue("MUIVerb", label);
        parent.SetValue("Icon", $"\"{exePath}\",0");
        parent.SetValue("SubCommands", string.Empty);
    }

    private static void AddSubCommand(string parentRegPath, string itemKey, string label, string commandLine, string exePath, string? appliesTo = null)
    {
        using var item = Registry.CurrentUser.CreateSubKey($@"{parentRegPath}\shell\{itemKey}");
        item.SetValue("MUIVerb", label);
        item.SetValue("Icon", $"\"{exePath}\",0");
        if (!string.IsNullOrEmpty(appliesTo))
            item.SetValue("AppliesTo", appliesTo);
        using var cmd = item.CreateSubKey("command");
        cmd.SetValue(string.Empty, commandLine);
    }

    private static void DeleteKeySafe(string regPath)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(regPath, false); } catch { }
    }
}
