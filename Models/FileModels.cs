using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Controls;

namespace FlowZip.Models;

public enum FileKind
{
    Folder,
    Archive,
    Image,
    Video,
    Audio,
    Table,
    Document,
    Font,
    Text,
    Other
}

public class FileEntryItem
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string ArchiveKey { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public FileKind Kind { get; set; }
    public long Size { get; set; }
    public long CompressedSize { get; set; }
    public DateTime? ModifiedTime { get; set; }

    public string Icon => Kind switch
    {
        FileKind.Folder => "📁",
        FileKind.Archive => "🗜️",
        FileKind.Image => "🖼️",
        FileKind.Video => "🎬",
        FileKind.Audio => "🎵",
        FileKind.Table => "📊",
        FileKind.Document => "📘",
        FileKind.Font => "🔤",
        FileKind.Text => "📄",
        _ => "📦"
    };

    public string TypeLabel => Kind switch
    {
        FileKind.Folder => "文件夹",
        FileKind.Archive => "压缩包",
        FileKind.Image => "图片",
        FileKind.Video => "视频",
        FileKind.Audio => "音频",
        FileKind.Table => "表格数据",
        FileKind.Document => "文档/电子书",
        FileKind.Font => "字体文件",
        FileKind.Text => "文本/代码",
        _ => System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext
            ? $"{ext} 文件"
            : "文件"
    };

    public string SizeText => IsDirectory ? "--" : FormatBytes(Size);
    public string CompressedSizeText => IsDirectory || CompressedSize <= 0 ? "--" : FormatBytes(CompressedSize);
    public string ModifiedText => ModifiedTime?.ToString("yyyy-MM-dd HH:mm") ?? "--";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "--";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{value:F1} {units[idx]}";
    }
}

public class WorkspaceTab : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private string _icon = "📄";
    private bool _isActive;

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string UniqueKey { get; set; } = string.Empty;
    public UserControl Content { get; set; } = null!;
    public bool CanClose { get; set; } = true;

    public string Title
    {
        get => _title;
        set { _title = value; OnPropertyChanged(); }
    }

    public string Icon
    {
        get => _icon;
        set { _icon = value; OnPropertyChanged(); }
    }

    public bool IsActive
    {
        get => _isActive;
        set { _isActive = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
