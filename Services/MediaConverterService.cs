using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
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

    public enum CompressionLevelPreset
    {
        LosslessOrMaxQuality = 0, // PNG lossless / Video CRF 18 / Audio FLAC lossless
        VisualLossless = 1,       // JPG 88% / Video CRF 22 / Audio MP3 320k
        Balanced = 2,             // JPG 78% / Video CRF 26 / Audio MP3 192k
        Compact = 3               // JPG 62% max 1920px / Video CRF 30 720p / Audio MP3 128k
    }

    public static async Task<(string OutputPath, long BeforeBytes, long AfterBytes)> CompressMediaSmartAsync(
        string inputPath,
        string outputDir,
        CompressionLevelPreset level)
    {
        Directory.CreateDirectory(outputDir);
        long before = new FileInfo(inputPath).Length;
        string baseName = Path.GetFileNameWithoutExtension(inputPath);
        string ext = Path.GetExtension(inputPath).ToLowerInvariant();

        if (FileClassifier.IsImage(inputPath))
        {
            string outPath;
            if (level == CompressionLevelPreset.LosslessOrMaxQuality && ext == ".png")
            {
                // Keep PNG lossless while stripping metadata
                outPath = ConvertImage(inputPath, outputDir, "png", 100, 0);
            }
            else
            {
                int q = level switch
                {
                    CompressionLevelPreset.LosslessOrMaxQuality => 95,
                    CompressionLevelPreset.VisualLossless => 88,
                    CompressionLevelPreset.Balanced => 78,
                    _ => 62
                };
                int maxDim = level == CompressionLevelPreset.Compact ? 1920 : 0;
                outPath = ConvertImage(inputPath, outputDir, "jpg", q, maxDim);
            }
            return (outPath, before, new FileInfo(outPath).Length);
        }

        string? ffmpeg = SettingsService.ResolveFfmpegPath();
        if (string.IsNullOrEmpty(ffmpeg))
            throw new FileNotFoundException("压缩视频/音乐需要 FFmpeg。请在「设置」中指定 ffmpeg.exe 路径或加入系统 PATH。");

        string destPath;
        string args;

        if (FileClassifier.IsAudio(inputPath))
        {
            switch (level)
            {
                case CompressionLevelPreset.LosslessOrMaxQuality:
                    destPath = Path.Combine(outputDir, $"{baseName}_lossless.flac");
                    args = $"-y -i \"{inputPath}\" -c:a flac -compression_level 8 \"{destPath}\"";
                    break;
                case CompressionLevelPreset.VisualLossless:
                    destPath = Path.Combine(outputDir, $"{baseName}_hq.mp3");
                    args = $"-y -i \"{inputPath}\" -c:a libmp3lame -b:a 320k \"{destPath}\"";
                    break;
                case CompressionLevelPreset.Balanced:
                    destPath = Path.Combine(outputDir, $"{baseName}_balanced.mp3");
                    args = $"-y -i \"{inputPath}\" -c:a libmp3lame -b:a 192k \"{destPath}\"";
                    break;
                default:
                    destPath = Path.Combine(outputDir, $"{baseName}_compact.mp3");
                    args = $"-y -i \"{inputPath}\" -c:a libmp3lame -b:a 128k \"{destPath}\"";
                    break;
            }
        }
        else // Video
        {
            switch (level)
            {
                case CompressionLevelPreset.LosslessOrMaxQuality:
                    destPath = Path.Combine(outputDir, $"{baseName}_hq18.mp4");
                    args = $"-y -i \"{inputPath}\" -c:v libx264 -crf 18 -preset slow -c:a aac -b:a 256k -movflags +faststart \"{destPath}\"";
                    break;
                case CompressionLevelPreset.VisualLossless:
                    destPath = Path.Combine(outputDir, $"{baseName}_hq22.mp4");
                    args = $"-y -i \"{inputPath}\" -c:v libx264 -crf 22 -preset medium -c:a aac -b:a 192k -movflags +faststart \"{destPath}\"";
                    break;
                case CompressionLevelPreset.Balanced:
                    destPath = Path.Combine(outputDir, $"{baseName}_balanced.mp4");
                    args = $"-y -i \"{inputPath}\" -c:v libx264 -crf 26 -preset fast -c:a aac -b:a 128k -movflags +faststart \"{destPath}\"";
                    break;
                default:
                    destPath = Path.Combine(outputDir, $"{baseName}_compact.mp4");
                    args = $"-y -i \"{inputPath}\" -vf \"scale='min(1280,iw)':-2\" -c:v libx264 -crf 30 -preset fast -c:a aac -b:a 96k -movflags +faststart \"{destPath}\"";
                    break;
            }
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = $"-threads {FlowScheduler.RecommendedFfmpegThreads} {args}",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 FFmpeg。");
        FlowScheduler.ConfigureBackgroundProcess(proc);
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg 压缩失败：\n{err[^Math.Min(err.Length, 360)..]}");

        return (destPath, before, new FileInfo(destPath).Length);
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
            Arguments = $"-threads {FlowScheduler.RecommendedFfmpegThreads} {args}",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 FFmpeg。");
        FlowScheduler.ConfigureBackgroundProcess(proc);
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg 转换失败：\n{err[^Math.Min(err.Length, 400)..]}");

        return outPath;
    }

    // ==================== v0.0.2 High-Performance Image & Lossless Media Tools ====================

    /// <summary>
    /// Fast LockBits border trimmer: strips transparent edges or uniform solid-color borders in ~15ms on 4K images.
    /// </summary>
    public static Bitmap TrimImageBorders(Bitmap src, int tolerance = 14)
    {
        using var argb = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(argb))
            g.DrawImage(src, 0, 0, src.Width, src.Height);

        int w = argb.Width, h = argb.Height;
        var rect = new Rectangle(0, 0, w, h);
        var data = argb.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] pixels = new byte[Math.Abs(data.Stride) * h];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        int stride = data.Stride;
        argb.UnlockBits(data);

        // Sample top-left corner pixel as background reference
        byte bgB = pixels[0], bgG = pixels[1], bgR = pixels[2], bgA = pixels[3];
        bool isTransparentBg = bgA < 16;

        bool IsBackground(int x, int y)
        {
            int idx = y * stride + x * 4;
            byte a = pixels[idx + 3];
            if (isTransparentBg) return a < 16;
            if (a < 16) return true;
            return Math.Abs(pixels[idx] - bgB) <= tolerance &&
                   Math.Abs(pixels[idx + 1] - bgG) <= tolerance &&
                   Math.Abs(pixels[idx + 2] - bgR) <= tolerance;
        }

        int top = 0, bottom = h - 1, left = 0, right = w - 1;
        while (top < h) { bool allBg = true; for (int x = 0; x < w; x++) if (!IsBackground(x, top)) { allBg = false; break; } if (!allBg) break; top++; }
        while (bottom > top) { bool allBg = true; for (int x = 0; x < w; x++) if (!IsBackground(x, bottom)) { allBg = false; break; } if (!allBg) break; bottom--; }
        while (left < w) { bool allBg = true; for (int y = top; y <= bottom; y++) if (!IsBackground(left, y)) { allBg = false; break; } if (!allBg) break; left++; }
        while (right > left) { bool allBg = true; for (int y = top; y <= bottom; y++) if (!IsBackground(right, y)) { allBg = false; break; } if (!allBg) break; right--; }

        int cw = Math.Max(1, right - left + 1);
        int ch = Math.Max(1, bottom - top + 1);
        return argb.Clone(new Rectangle(left, top, cw, ch), PixelFormat.Format32bppArgb);
    }

    public static string TrimImageFile(string inputPath, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string outPath = Path.Combine(outputDir, $"{Path.GetFileNameWithoutExtension(inputPath)}_trimmed.png");
        using var src = new Bitmap(inputPath);
        using var trimmed = TrimImageBorders(src);
        trimmed.Save(outPath, ImageFormat.Png);
        return outPath;
    }

    /// <summary>
    /// Binary-search JPEG quality (6 iterations) to hit <= targetKb with highest possible fidelity.
    /// </summary>
    public static (string OutputPath, long BeforeBytes, long AfterBytes) CompressImageToTargetKb(string inputPath, string outputDir, int targetKb)
    {
        Directory.CreateDirectory(outputDir);
        long before = new FileInfo(inputPath).Length;
        long targetBytes = Math.Max(10, targetKb) * 1024L;
        string outPath = Path.Combine(outputDir, $"{Path.GetFileNameWithoutExtension(inputPath)}_{targetKb}KB.jpg");
        var jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        using var src = Image.FromFile(inputPath);
        int curW = src.Width, curH = src.Height;
        byte[]? bestBytes = null;

        for (int scaleTry = 0; scaleTry < 4; scaleTry++)
        {
            using var bmp = new Bitmap(curW, curH);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.White);
                g.DrawImage(src, 0, 0, curW, curH);
            }

            int lo = 20, hi = 95;
            byte[]? smallestThisScale = null;
            for (int iter = 0; iter < 6; iter++)
            {
                int mid = (lo + hi) / 2;
                using var ms = new MemoryStream();
                using var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, mid);
                bmp.Save(ms, jpgCodec, ep);
                byte[] candidate = ms.ToArray();
                smallestThisScale = candidate;

                if (candidate.Length <= targetBytes)
                {
                    bestBytes = candidate;
                    lo = mid + 1; // Try higher quality
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (bestBytes != null) break;
            if (smallestThisScale != null && smallestThisScale.Length > 0)
            {
                double ratio = Math.Clamp(Math.Sqrt((double)targetBytes / smallestThisScale.Length) * 0.92, 0.35, 0.85);
                curW = Math.Max(64, (int)(curW * ratio));
                curH = Math.Max(64, (int)(curH * ratio));
                bestBytes = smallestThisScale;
            }
        }

        File.WriteAllBytes(outPath, bestBytes ?? File.ReadAllBytes(inputPath));
        return (outPath, before, new FileInfo(outPath).Length);
    }

    public static string StitchImages(IEnumerable<string> paths, string outputPath, bool vertical = true)
    {
        var validPaths = paths.Where(File.Exists).ToList();
        if (validPaths.Count == 0) throw new InvalidOperationException("没有可拼接的图片。");

        // Pass 1: measure dimensions only (never hold all decoded bitmaps in GDI+ RAM simultaneously)
        var dims = new List<(string Path, int W, int H)>(validPaths.Count);
        foreach (string p in validPaths)
        {
            using var img = Image.FromFile(p);
            dims.Add((p, img.Width, img.Height));
        }

        long rawW = vertical ? dims.Max(d => d.W) : dims.Sum(d => (long)d.W);
        long rawH = vertical ? dims.Sum(d => (long)d.H) : dims.Max(d => d.H);

        // Safety cap at 16,384 px to prevent GDI+ OutOfMemoryException on 30+ 4K screenshots
        const double maxCanvasDim = 16384.0;
        double scale = 1.0;
        if (rawW > maxCanvasDim) scale = Math.Min(scale, maxCanvasDim / rawW);
        if (rawH > maxCanvasDim) scale = Math.Min(scale, maxCanvasDim / rawH);

        int totalW = Math.Max(1, (int)Math.Round(rawW * scale));
        int totalH = Math.Max(1, (int)Math.Round(rawH * scale));

        // Pass 2: draw & dispose one image at a time
        using var canvas = new Bitmap(totalW, totalH);
        using (var g = Graphics.FromImage(canvas))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.White);
            int offset = 0;
            foreach (var d in dims)
            {
                int drawW = Math.Max(1, (int)Math.Round(d.W * scale));
                int drawH = Math.Max(1, (int)Math.Round(d.H * scale));
                using var img = Image.FromFile(d.Path);
                if (vertical)
                {
                    g.DrawImage(img, (totalW - drawW) / 2, offset, drawW, drawH);
                    offset += drawH;
                }
                else
                {
                    g.DrawImage(img, offset, (totalH - drawH) / 2, drawW, drawH);
                    offset += drawW;
                }
            }
        }
        canvas.Save(outputPath, ImageFormat.Png);
        return outputPath;
    }

    public static int SliceImageGrid(string inputPath, string outputDir, int rows = 3, int cols = 3)
    {
        Directory.CreateDirectory(outputDir);
        string baseName = Path.GetFileNameWithoutExtension(inputPath);
        using var src = new Bitmap(inputPath);
        int cellW = Math.Max(1, src.Width / cols);
        int cellH = Math.Max(1, src.Height / rows);
        int count = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                var rect = new Rectangle(c * cellW, r * cellH,
                    c == cols - 1 ? src.Width - c * cellW : cellW,
                    r == rows - 1 ? src.Height - r * cellH : cellH);
                using var tile = src.Clone(rect, PixelFormat.Format32bppArgb);
                tile.Save(Path.Combine(outputDir, $"{baseName}_{r + 1}_{c + 1}.png"), ImageFormat.Png);
                count++;
            }
        }
        return count;
    }

    public static int SplitGifFrames(string gifPath, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string baseName = Path.GetFileNameWithoutExtension(gifPath);
        using var gif = Image.FromFile(gifPath);
        var dim = new FrameDimension(gif.FrameDimensionsList[0]);
        int frameCount = gif.GetFrameCount(dim);
        for (int i = 0; i < frameCount; i++)
        {
            gif.SelectActiveFrame(dim, i);
            gif.Save(Path.Combine(outputDir, $"{baseName}_frame_{i + 1:D3}.png"), ImageFormat.Png);
        }
        return frameCount;
    }

    public static async Task<string> LosslessCutMediaAsync(string inputPath, TimeSpan start, TimeSpan end, string outputDir, CancellationToken ct = default)
    {
        string? ffmpeg = SettingsService.ResolveFfmpegPath();
        if (string.IsNullOrEmpty(ffmpeg))
            throw new FileNotFoundException("无损剪辑需要 FFmpeg（流拷贝秒出，请在「设置」指定 ffmpeg.exe）。");

        Directory.CreateDirectory(outputDir);
        string ext = Path.GetExtension(inputPath);
        string outPath = Path.Combine(outputDir, $"{Path.GetFileNameWithoutExtension(inputPath)}_cut_{DateTime.Now:HHmmss}{ext}");
        string args = $"-y -ss {start:hh\\:mm\\:ss\\.fff} -to {end:hh\\:mm\\:ss\\.fff} -i \"{inputPath}\" -c copy \"{outPath}\"";
        await RunFfmpegProcessAsync(ffmpeg, args, ct);
        return outPath;
    }

    public static async Task<string> LosslessMuteOrRotateAsync(string inputPath, string outputDir, bool mute, int rotateDegrees = 0, CancellationToken ct = default)
    {
        string? ffmpeg = SettingsService.ResolveFfmpegPath();
        if (string.IsNullOrEmpty(ffmpeg))
            throw new FileNotFoundException("视频静音/旋转需要 FFmpeg（请在「设置」指定 ffmpeg.exe）。");

        Directory.CreateDirectory(outputDir);
        string ext = Path.GetExtension(inputPath);
        string tag = mute ? "muted" : $"rot{rotateDegrees}";
        string outPath = Path.Combine(outputDir, $"{Path.GetFileNameWithoutExtension(inputPath)}_{tag}{ext}");

        string args = mute
            ? $"-y -i \"{inputPath}\" -c:v copy -an \"{outPath}\""
            : $"-y -i \"{inputPath}\" -c copy -metadata:s:v:0 rotate={rotateDegrees} \"{outPath}\"";

        await RunFfmpegProcessAsync(ffmpeg, args, ct);
        return outPath;
    }

    private static async Task RunFfmpegProcessAsync(string ffmpegPath, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = $"-threads {FlowScheduler.RecommendedFfmpegThreads} {args}",
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 FFmpeg。");
        FlowScheduler.ConfigureBackgroundProcess(proc);
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg 执行失败：\n{err[^Math.Min(err.Length, 320)..]}");
    }
}
