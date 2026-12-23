using System.Drawing;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using FlowZip.Models;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace FlowZip.Services;

public static class OcrAndExifService
{
    public static async Task<string> RecognizeTextOfflineAsync(string imagePath)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new PlatformNotSupportedException("系统原生离线 OCR 需要 Windows 10 (2004+) 或 Windows 11；Windows 7/8 下看图、编辑与 EXIF 功能均不受影响。");

        return await RecognizeTextWin10Async(imagePath);
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<string> RecognizeTextWin10Async(string imagePath)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("zh-Hans-CN"))
            ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));

        if (engine == null)
            throw new InvalidOperationException("当前 Windows 系统未安装可用的 OCR 语言包（可在系统「设置 → 时间和语言 → 语言」中添加中文/英文）。");

        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(imagePath));
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var result = await engine.RecognizeAsync(softwareBitmap);
        var sb = new StringBuilder();
        foreach (var line in result.Lines)
            sb.AppendLine(line.Text);

        return sb.ToString().Trim();
    }

    public static string ReadExifSummary(string imagePath)
    {
        var sb = new StringBuilder();
        var fi = new FileInfo(imagePath);
        sb.AppendLine($"文件名：{fi.Name}");
        sb.AppendLine($"文件大小：{FileEntryItem.FormatBytes(fi.Length)}");
        sb.AppendLine($"修改时间：{fi.LastWriteTime:yyyy-MM-dd HH:mm:ss}");

        using var img = Image.FromFile(imagePath);
        sb.AppendLine($"像素尺寸：{img.Width} × {img.Height} px");
        sb.AppendLine($"水平/垂直 DPI：{img.HorizontalResolution:F0} × {img.VerticalResolution:F0}");
        sb.AppendLine($"像素格式：{img.PixelFormat}");

        var props = img.PropertyItems.ToDictionary(p => p.Id, p => p);
        string? GetAscii(int id) =>
            props.TryGetValue(id, out var p) && p.Value != null
                ? Encoding.ASCII.GetString(p.Value).Trim('\0', ' ')
                : null;

        string? GetRational(int id, bool asFraction = false)
        {
            if (!props.TryGetValue(id, out var p) || p.Value == null || p.Value.Length < 8) return null;
            uint num = BitConverter.ToUInt32(p.Value, 0);
            uint den = BitConverter.ToUInt32(p.Value, 4);
            if (den == 0) return null;
            if (asFraction && num < den) return $"{num}/{den}";
            return ((double)num / den).ToString("0.##");
        }

        string? make = GetAscii(0x010F);
        string? model = GetAscii(0x0110);
        string? dateTaken = GetAscii(0x9003);
        string? software = GetAscii(0x0131);
        string? exposure = GetRational(0x829A, asFraction: true);
        string? fNumber = GetRational(0x829D);
        string? focal = GetRational(0x920A);
        string? iso = props.TryGetValue(0x8827, out var isoProp) && isoProp.Value != null && isoProp.Value.Length >= 2
            ? BitConverter.ToUInt16(isoProp.Value, 0).ToString()
            : null;

        bool hasExif = false;
        void AppendIf(string label, string? val)
        {
            if (string.IsNullOrWhiteSpace(val)) return;
            if (!hasExif) { sb.AppendLine("\n── EXIF 拍摄元数据 ──"); hasExif = true; }
            sb.AppendLine($"{label}：{val}");
        }

        AppendIf("相机品牌", make);
        AppendIf("相机型号", model);
        AppendIf("拍摄时间", dateTaken);
        AppendIf("快门速度", exposure != null ? $"{exposure} s" : null);
        AppendIf("光圈值", fNumber != null ? $"f/{fNumber}" : null);
        AppendIf("ISO 感光度", iso);
        AppendIf("焦距", focal != null ? $"{focal} mm" : null);
        AppendIf("处理软件", software);

        if (!hasExif)
            sb.AppendLine("\n（未检测到 EXIF 相机拍摄元数据，或已被清除）");

        return sb.ToString();
    }
}
