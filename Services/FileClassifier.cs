using System.IO;
using FlowZip.Models;

namespace FlowZip.Services;

public static class FileClassifier
{
    private static readonly HashSet<string> ArchiveExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cbz", ".cbr"
    };

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".ico", ".tif", ".tiff"
    };

    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".flv", ".mpg", ".mpeg"
    };

    private static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma"
    };

    private static readonly HashSet<string> TableExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".tsv", ".xlsx"
    };

    private static readonly HashSet<string> DocumentExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".docx", ".epub", ".rtf"
    };

    private static readonly HashSet<string> FontExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ttf", ".otf"
    };

    private static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".xml", ".yaml", ".yml",
        ".ini", ".cfg", ".conf", ".log", ".cs", ".py", ".js", ".ts", ".jsx", ".tsx",
        ".html", ".htm", ".css", ".scss", ".cpp", ".c", ".h", ".hpp", ".java", ".go",
        ".rs", ".lua", ".sql", ".sh", ".ps1", ".bat", ".cmd", ".gitignore", ".csproj", ".xaml", ".svg"
    };

    public static FileKind Classify(string path, bool isDirectory = false)
    {
        if (isDirectory) return FileKind.Folder;
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return FileKind.Other;
        if (ArchiveExts.Contains(ext)) return FileKind.Archive;
        if (ImageExts.Contains(ext)) return FileKind.Image;
        if (VideoExts.Contains(ext)) return FileKind.Video;
        if (AudioExts.Contains(ext)) return FileKind.Audio;
        if (TableExts.Contains(ext)) return FileKind.Table;
        if (DocumentExts.Contains(ext)) return FileKind.Document;
        if (FontExts.Contains(ext)) return FileKind.Font;
        if (TextExts.Contains(ext)) return FileKind.Text;
        return FileKind.Other;
    }

    public static bool IsArchive(string path) => ArchiveExts.Contains(Path.GetExtension(path));
    public static bool IsImage(string path) => ImageExts.Contains(Path.GetExtension(path));
    public static bool IsVideo(string path) => VideoExts.Contains(Path.GetExtension(path));
    public static bool IsAudio(string path) => AudioExts.Contains(Path.GetExtension(path));
    public static bool IsMedia(string path) => IsVideo(path) || IsAudio(path);
    public static bool IsText(string path) => TextExts.Contains(Path.GetExtension(path));
}
