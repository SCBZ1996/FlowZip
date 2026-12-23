using Microsoft.Win32;

namespace FlowZip.Services;

/// <summary>
/// Registers/Unregisters unified HKCU context menu ("顺压 FlowZip") honoring per-category user toggles.
/// </summary>
public static class ContextMenuService
{
    private const string MenuKeyName = "FlowZipMenu";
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
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\*\shell\{MenuKeyName}");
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

        // 1. Unified single cascading menu for files
        string allFilesBase = $@"Software\Classes\*\shell\{MenuKeyName}";
        CreateParentMenu(allFilesBase, "顺压 FlowZip", exe);

        if (s.ContextMenuArchives)
        {
            AddSubCommand(allFilesBase, "01_SmartExtract", "⚡ 智能解压（推荐）", $"\"{exe}\" --smart-extract \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesBase, "02_ExtractHere", "📂 解压到当前文件夹", $"\"{exe}\" --extract-here \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesBase, "03_ExtractFolder", "📁 解压到同名文件夹", $"\"{exe}\" --extract-folder \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesBase, "04_ExtractTo", "🎯 解压到指定位置...", $"\"{exe}\" --extract-to \"%1\"", exe, ArchiveAppliesTo);
            AddSubCommand(allFilesBase, "05_OpenPreview", "👁 免解压直看 / 打开", $"\"{exe}\" \"%1\"", exe, ArchiveAppliesTo);
        }

        if (s.ContextMenuImages)
        {
            AddSubCommand(allFilesBase, "10_ViewImage", "🖼️ 用顺压看图打开", $"\"{exe}\" \"%1\"", exe, ImageAppliesTo);
        }

        if (s.ContextMenuMedia)
        {
            AddSubCommand(allFilesBase, "20_PlayMedia", "🎬 用顺压播放器播放", $"\"{exe}\" \"%1\"", exe, MediaAppliesTo);
        }

        if (s.ContextMenuGeneral)
        {
            AddSubCommand(allFilesBase, "30_CompressZip", "🗜️ 快速压缩为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe, NonArchiveAppliesTo);
            AddSubCommand(allFilesBase, "31_OpenFile", "👁 用顺压打开查看", $"\"{exe}\" \"%1\"", exe, NonArchiveAppliesTo);

            // 2. Folder cascading menu
            string dirBase = $@"Software\Classes\Directory\shell\{MenuKeyName}";
            CreateParentMenu(dirBase, "顺压 FlowZip", exe);
            AddSubCommand(dirBase, "01_CompressZip", "🗜️ 压缩文件夹为 ZIP", $"\"{exe}\" --compress-zip \"%1\"", exe);
            AddSubCommand(dirBase, "02_Open", "📁 用顺压浏览文件夹", $"\"{exe}\" \"%1\"", exe);
        }
    }

    public static void Unregister()
    {
        foreach (string ext in ArchiveExtensions)
            DeleteKeySafe($@"Software\Classes\SystemFileAssociations\{ext}\shell\{LegacyArchiveMenuKeyName}");
        DeleteKeySafe($@"Software\Classes\*\shell\{MenuKeyName}");
        DeleteKeySafe($@"Software\Classes\Directory\shell\{MenuKeyName}");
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
