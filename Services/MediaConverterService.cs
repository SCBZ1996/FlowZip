using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace FlowZip.Services;

public static class MediaConverterService
{
    public static string ConvertImage(
        string inputPath,
        string outputDir,
        string targetFormat,
        int jpegQuality = 88,
        int maxDimension = 0)
    {
        Directory.CreateDirectory(outputDir);
        string ext = targetFormat.TrimStart('.').ToLowerInvariant();
        string baseName = Path.GetFileNameWithoutExtension(inputPath);
        string outPath = Path.Combine(outputDir, $"{baseName}.{ext}");
        if (string.Equals(outPath, inputPath, StringComparison.OrdinalIgnoreCase))
            outPath = Path.Combine(outputDir, $"{baseName}_converted.{ext}");

        using var srcImg = Image.FromFile(inputPath);
        int w = srcImg.Width;
        int h = srcImg.Height;

        if (maxDimension > 0 && (w > maxDimension || h > maxDimension))
        {
            double ratio = Math.Min((double)maxDimension / w, (double)maxDimension / h);
            w = Math.Max(1, (int)Math.Round(w * ratio));
            h = Math.Max(1, (int)Math.Round(h * ratio));
        }

        // Drawing onto a fresh Bitmap also automatically strips EXIF metadata!
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (ext is "jpg" or "jpeg" or "bmp")
                g.Clear(Color.White);
            g.DrawImage(srcImg, 0, 0, w, h);
        }

        switch (ext)
        {
            case "jpg":
            case "jpeg":
                var jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using (var encParams = new EncoderParameters(1))
                {
                    encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(jpegQuality, 10, 100));
                    bmp.Save(outPath, jpgCodec, encParams);
                }
                break;

            case "bmp":
                bmp.Save(outPath, ImageFormat.Bmp);
                break;

            case "ico":
                SaveAsIco(bmp, outPath);
                break;

            default:
                bmp.Save(outPath, ImageFormat.Png);
                break;
        }

        return outPath;
    }

    private static void SaveAsIco(Bitmap source, string outPath)
    {
        int size = Math.Min(256, Math.Max(source.Width, source.Height));
        using var iconBmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(iconBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            double ratio = Math.Min((double)size / source.Width, (double)size / source.Height);
            int dw = (int)(source.Width * ratio);
            int dh = (int)(source.Height * ratio);
            g.DrawImage(source, (size - dw) / 2, (size - dh) / 2, dw, dh);
        }

        using var pngMs = new MemoryStream();
        iconBmp.Save(pngMs, ImageFormat.Png);
        byte[] pngBytes = pngMs.ToArray();

        using var fs = File.Create(outPath);
        using var bw = new BinaryWriter(fs);
        bw.Write((short)0);
        bw.Write((short)1); // ICO type
        bw.Write((short)1); // 1 image
        bw.Write((byte)(size >= 256 ? 0 : size));
        bw.Write((byte)(size >= 256 ? 0 : size));
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write((short)1);
        bw.Write((short)32);
        bw.Write(pngBytes.Length);
        bw.Write(22); // Header (6) + Directory (16)
        bw.Write(pngBytes);
    }

    /// <summary>
    /// Native zero-dependency multi-image to PDF 1.4 compiler (embeds JPEG streams cleanly).
    /// </summary>
    public static string MergeImagesToPdf(IEnumerable<string> imagePaths, string outputPdfPath, int jpegQuality = 90)
    {
        var pages = new List<(byte[] JpegBytes, int Width, int Height)>();
        var jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        foreach (string path in imagePaths)
        {
            using var img = Image.FromFile(path);
            using var bmp = new Bitmap(img.Width, img.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            using var ms = new MemoryStream();
            using var encParams = new EncoderParameters(1);
            encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(jpegQuality, 30, 100));
            bmp.Save(ms, jpgCodec, encParams);
            pages.Add((ms.ToArray(), img.Width, img.Height));
        }

        if (pages.Count == 0)
            throw new InvalidOperationException("没有可合并的图片。");

        using var fs = File.Create(outputPdfPath);
        var offsets = new List<long>();

        void WriteAscii(string s) => fs.Write(Encoding.ASCII.GetBytes(s));

        WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // Object 1: Catalog
        offsets.Add(fs.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // Object 2: Pages
        int firstPageObj = 3;
        var kids = new StringBuilder();
        for (int i = 0; i < pages.Count; i++)
            kids.Append($"{firstPageObj + i * 3} 0 R ");
        offsets.Add(fs.Position);
        WriteAscii($"2 0 obj\n<< /Type /Pages /Count {pages.Count} /Kids [ {kids}] >>\nendobj\n");

        // Each page uses 3 objects: Page, Image XObject, Content Stream
        for (int i = 0; i < pages.Count; i++)
        {
            int pageObj = firstPageObj + i * 3;
            int imgObj = pageObj + 1;
            int contentObj = pageObj + 2;
            var (jpeg, w, h) = pages[i];

            // Scale to reasonable PDF points (72 DPI)
            double ptW = w * 0.75;
            double ptH = h * 0.75;

            offsets.Add(fs.Position);
            WriteAscii(
                $"{pageObj} 0 obj\n" +
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {ptW:F2} {ptH:F2}] " +
                $"/Resources << /XObject << /Im0 {imgObj} 0 R >> >> /Contents {contentObj} 0 R >>\nendobj\n");

            offsets.Add(fs.Position);
            WriteAscii(
                $"{imgObj} 0 obj\n" +
                $"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} " +
                $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            fs.Write(jpeg, 0, jpeg.Length);
            WriteAscii("\nendstream\nendobj\n");

            string drawCmd = $"q\n{ptW:F2} 0 0 {ptH:F2} 0 0 cm\n/Im0 Do\nQ\n";
            offsets.Add(fs.Position);
            WriteAscii($"{contentObj} 0 obj\n<< /Length {drawCmd.Length} >>\nstream\n{drawCmd}endstream\nendobj\n");
        }

        long xrefPos = fs.Position;
        WriteAscii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long off in offsets)
            WriteAscii($"{off:D10} 00000 n \n");

        WriteAscii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return outputPdfPath;
    }

    public static async Task<string> RunFfmpegConvertAsync(string inputPath, string outputDir, string preset)
    {
        string? ffmpeg = SettingsService.ResolveFfmpegPath();
        if (string.IsNullOrEmpty(ffmpeg))
            throw new FileNotFoundException("未检测到 FFmpeg。请在「设置」中指定 ffmpeg.exe 路径，或将其加入系统 PATH。");

        Directory.CreateDirectory(outputDir);
        string baseName = Path.GetFileNameWithoutExtension(inputPath);
        string outPath;
        string args;

        switch (preset)
        {
            case "mp3":
                outPath = Path.Combine(outputDir, $"{baseName}.mp3");
                args = $"-y -i \"{inputPath}\" -vn -acodec libmp3lame -q:a 2 \"{outPath}\"";
                break;
            case "gif":
                outPath = Path.Combine(outputDir, $"{baseName}.gif");
                args = $"-y -i \"{inputPath}\" -vf \"fps=12,scale=640:-1:flags=lanczos\" \"{outPath}\"";
                break;
            default: // mp4 compress
                outPath = Path.Combine(outputDir, $"{baseName}_compressed.mp4");
                args = $"-y -i \"{inputPath}\" -c:v libx264 -crf 26 -preset fast -c:a aac \"{outPath}\"";
                break;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 FFmpeg。");
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg 转换失败：\n{err[^Math.Min(err.Length, 400)..]}");

        return outPath;
    }
}
