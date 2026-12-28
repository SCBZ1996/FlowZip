using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using FlowZip.Models;

namespace FlowZip.Services;

public static class OcrAndExifService
{
    public static async Task<string> RecognizeTextOfflineAsync(string imagePath)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new PlatformNotSupportedException("系统原生离线 OCR 需要 Windows 10 (2004+) 或 Windows 11；Windows 7/8 下看图、编辑与 EXIF 功能均不受影响。");

        string fullPath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("找不到待识别的图片文件。", fullPath);

        return await RecognizeTextWin10Async(fullPath);
    }

    /// <summary>
    /// Invokes Windows 10/11 built-in WinRT OcrEngine via system Windows PowerShell 5.1,
    /// preserving 100% native offline OCR accuracy without bundling the 20.3 MB Microsoft.Windows.SDK.NET.dll.
    /// </summary>
    private static async Task<string> RecognizeTextWin10Async(string fullPath)
    {
        const string psScript = @"
param([string]$ImgPath)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function AwaitOp($WinRtTask, $ResultType) {
  $netTask = $asTaskGeneric.MakeGenericMethod($ResultType).Invoke($null, @($WinRtTask))
  $netTask.Wait(-1) | Out-Null
  return $netTask.Result
}
[Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime] | Out-Null
[Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime] | Out-Null
[Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime] | Out-Null
[Windows.Globalization.Language, Windows.Globalization, ContentType=WindowsRuntime] | Out-Null

$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('zh-Hans-CN')) }
if ($null -eq $engine) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('en-US')) }
if ($null -eq $engine) { throw 'NO_OCR_LANG' }

$file = AwaitOp ([Windows.Storage.StorageFile]::GetFileFromPathAsync($ImgPath)) ([Windows.Storage.StorageFile])
$stream = AwaitOp ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
try {
  $decoder = AwaitOp ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
  $bitmap = AwaitOp ($decoder.GetSoftwareBitmapAsync([Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8, [Windows.Graphics.Imaging.BitmapAlphaMode]::Premultiplied)) ([Windows.Graphics.Imaging.SoftwareBitmap])
  try {
    $res = AwaitOp ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
    foreach ($line in $res.Lines) { [Console]::WriteLine($line.Text) }
  } finally { $bitmap.Dispose() }
} finally { $stream.Dispose() }
";
        string tempScript = Path.Combine(Path.GetTempPath(), $"flowzip_ocr_{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(tempScript, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tempScript}\" -ImgPath \"{fullPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动系统 OCR 服务进程。");
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            string stdout = (await stdoutTask).Trim();
            string stderr = (await stderrTask).Trim();

            if (proc.ExitCode != 0)
            {
                if (stderr.Contains("NO_OCR_LANG", StringComparison.Ordinal))
                    throw new InvalidOperationException("当前 Windows 系统未安装可用的 OCR 语言包（可在系统「设置 → 时间和语言 → 语言」中添加中文/英文）。");
                throw new InvalidOperationException($"系统离线 OCR 执行失败：{stderr}");
            }
            return stdout;
        }
        finally
        {
            try { File.Delete(tempScript); } catch { }
        }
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
