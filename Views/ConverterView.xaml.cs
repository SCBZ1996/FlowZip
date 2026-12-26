using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class ConverterView : UserControl, IDisposable
{
    private readonly ObservableCollection<string> _files = new();
    private CancellationTokenSource? _ffmpegCts;

    public void Dispose()
    {
        _ffmpegCts?.Cancel();
        _ffmpegCts?.Dispose();
        _ffmpegCts = null;
    }

    public ConverterView(IEnumerable<string>? initialFiles = null)
    {
        InitializeComponent();
        FilesListBox.ItemsSource = _files;
        if (initialFiles != null)
        {
            foreach (var f in initialFiles.Where(File.Exists))
                _files.Add(f);

            // Auto-select relevant workshop tab
            if (_files.Any(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
                WorkshopTabs.SelectedIndex = 2;
            else if (_files.Any(FileClassifier.IsMedia))
                WorkshopTabs.SelectedIndex = 1;
        }
        RefreshFfmpegStatus();
        Unloaded += (_, _) => { _ffmpegCts?.Cancel(); _ffmpegCts?.Dispose(); _ffmpegCts = null; };
    }

    private void RefreshFfmpegStatus()
    {
        string? ff = SettingsService.ResolveFfmpegPath();
        FfmpegStatusText.Text = string.IsNullOrEmpty(ff)
            ? "未检测到 ffmpeg.exe（可在「设置」中指定路径）"
            : $"已就绪：{ff}";
    }

    private void OnQualityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (QualityText != null)
            QualityText.Text = $"{(int)e.NewValue}%";
    }

    private void OnAddFilesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要处理的文件（图片 / 音视频 / PDF / CSV / 文本）", Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (string f in dlg.FileNames)
            if (!_files.Contains(f)) _files.Add(f);
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => _files.Clear();

    private void OnFilesDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
        {
            foreach (string p in paths.Where(File.Exists))
                if (!_files.Contains(p)) _files.Add(p);
        }
    }

    // ==================== 1. Image Workshop ====================
    private async void OnSmartCompressImagesClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加图片文件到左侧列表。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var level = (MediaConverterService.CompressionLevelPreset)Math.Clamp(ImgCompressLevelBox.SelectedIndex, 0, 3);
        string outDir = Path.Combine(Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory, "FlowZip_Compressed");
        StatusText.Text = $"正在智能压缩 {imgs.Count} 张图片...";
        long totalBefore = 0, totalAfter = 0;
        try
        {
            foreach (string f in imgs)
            {
                var (_, before, after) = await MediaConverterService.CompressMediaSmartAsync(f, outDir, level);
                totalBefore += before;
                totalAfter += after;
            }
            double savedPct = totalBefore > 0 ? (1.0 - (double)totalAfter / totalBefore) * 100.0 : 0;
            StatusText.Text = $"✅ 压缩完成！{FlowZip.Models.FileEntryItem.FormatBytes(totalBefore)} → {FlowZip.Models.FileEntryItem.FormatBytes(totalAfter)}（节省 {savedPct:F1}%）";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { StatusText.Text = "压缩失败"; System.Windows.MessageBox.Show(ex.Message, "顺压图片工坊", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnTargetKbCompressClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加图片文件到左侧列表。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!int.TryParse(TargetKbBox.Text.Trim(), out int targetKb) || targetKb < 10)
        {
            System.Windows.MessageBox.Show("请输入有效的目标 KB 数值（≥ 10）。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory, $"FlowZip_Under{targetKb}KB");
        StatusText.Text = $"正在二分逼近压缩 {imgs.Count} 张图片至 ≤{targetKb}KB...";
        try
        {
            await FlowScheduler.RunHeavyComputeAsync(() =>
            {
                foreach (string f in imgs)
                    MediaConverterService.CompressImageToTargetKb(f, outDir, targetKb);
            });
            StatusText.Text = $"✅ 目标体积压缩完成！输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"压缩失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnConvertImagesClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("列表中没有可转换的图片文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string fmt = ImageFormatBox.SelectedIndex switch { 0 => "jpg", 1 => "png", 2 => "ico", _ => "bmp" };
        int quality = (int)QualitySlider.Value;
        int.TryParse(MaxDimBox.Text, out int maxDim);
        string outDir = Path.Combine(Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory, $"FlowZip_{fmt.ToUpperInvariant()}");

        StatusText.Text = $"正在转换 {imgs.Count} 张图片...";
        try
        {
            await Task.Run(() =>
            {
                foreach (string img in imgs)
                    MediaConverterService.ConvertImage(img, outDir, fmt, quality, maxDim);
            });
            StatusText.Text = $"转换完成！共 {imgs.Count} 张图片，输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { StatusText.Text = "转换失败"; System.Windows.MessageBox.Show($"图片转换失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnMergePdfClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加至少一张图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存合并后的 PDF",
            InitialDirectory = Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory,
            FileName = "顺压图集.pdf",
            Filter = "PDF 文档 (*.pdf)|*.pdf"
        };
        if (dlg.ShowDialog() != true) return;

        StatusText.Text = $"正在将 {imgs.Count} 张图片合并为 PDF...";
        try
        {
            int q = (int)QualitySlider.Value;
            await Task.Run(() => MediaConverterService.MergeImagesToPdf(imgs, dlg.FileName, q));
            StatusText.Text = $"PDF 已生成：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"合并 PDF 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OnStitchVerticalClick(object sender, RoutedEventArgs e) => StitchImagesCore(vertical: true);
    private void OnStitchHorizontalClick(object sender, RoutedEventArgs e) => StitchImagesCore(vertical: false);

    private async void StitchImagesCore(bool vertical)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count < 2)
        {
            System.Windows.MessageBox.Show("请先向左侧列表添加至少 2 张图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = vertical ? "保存竖向拼接长图" : "保存横向拼接图",
            InitialDirectory = Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory,
            FileName = vertical ? "顺压长图.png" : "顺压横拼.png",
            Filter = "PNG 图片 (*.png)|*.png|JPG 图片 (*.jpg)|*.jpg"
        };
        if (dlg.ShowDialog() != true) return;

        StatusText.Text = $"正在拼接 {imgs.Count} 张图片...";
        try
        {
            await FlowScheduler.RunHeavyComputeAsync(() => MediaConverterService.StitchImages(imgs, dlg.FileName, vertical));
            StatusText.Text = $"✅ 拼图完成：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"拼图失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnSliceGridClick(object sender, RoutedEventArgs e)
    {
        string? img = _files.FirstOrDefault(FileClassifier.IsImage);
        if (img == null)
        {
            System.Windows.MessageBox.Show("请先添加一张图片到左侧列表。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(img) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(img)}_九宫格");
        StatusText.Text = "正在切分 3×3 九宫格...";
        try
        {
            int count = await Task.Run(() => MediaConverterService.SliceImageGrid(img, outDir, 3, 3));
            StatusText.Text = $"✅ 已切分 {count} 张九宫格图片：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"切图失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnTrimBordersClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加图片文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(imgs[0]) ?? Environment.CurrentDirectory, "FlowZip_Trimmed");
        StatusText.Text = $"正在使用 LockBits 高速裁剪 {imgs.Count} 张图片白边/透明边...";
        try
        {
            await Task.Run(() =>
            {
                foreach (string img in imgs)
                    MediaConverterService.TrimImageFile(img, outDir);
            });
            StatusText.Text = $"✅ 裁边完成！输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"裁边失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnSplitGifFramesClick(object sender, RoutedEventArgs e)
    {
        string? gif = _files.FirstOrDefault(f => f.EndsWith(".gif", StringComparison.OrdinalIgnoreCase));
        if (gif == null)
        {
            System.Windows.MessageBox.Show("请先添加一个 .gif 动图文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(gif) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(gif)}_frames");
        StatusText.Text = "正在拆分 GIF 动图所有帧...";
        try
        {
            int count = await Task.Run(() => MediaConverterService.SplitGifFrames(gif, outDir));
            StatusText.Text = $"✅ 已拆出 {count} 帧 PNG：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"GIF 拆帧失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ==================== 2. Media Workshop ====================
    private CancellationToken ResetFfmpegToken()
    {
        _ffmpegCts?.Cancel();
        _ffmpegCts?.Dispose();
        _ffmpegCts = new CancellationTokenSource();
        return _ffmpegCts.Token;
    }

    private async void OnSmartCompressMediaClick(object sender, RoutedEventArgs e)
    {
        var targets = _files.Where(FileClassifier.IsMedia).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加视频或音乐文件到左侧列表。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var level = (MediaConverterService.CompressionLevelPreset)Math.Clamp(MediaCompressLevelBox.SelectedIndex, 0, 3);
        string outDir = Path.Combine(Path.GetDirectoryName(targets[0]) ?? Environment.CurrentDirectory, "FlowZip_Compressed");
        StatusText.Text = $"正在高质量压制 {targets.Count} 个音视频文件...";
        long totalBefore = 0, totalAfter = 0;
        try
        {
            foreach (string f in targets)
            {
                var (_, before, after) = await MediaConverterService.CompressMediaSmartAsync(f, outDir, level);
                totalBefore += before;
                totalAfter += after;
            }
            double savedPct = totalBefore > 0 ? (1.0 - (double)totalAfter / totalBefore) * 100.0 : 0;
            StatusText.Text = $"✅ 压制完成！{FlowZip.Models.FileEntryItem.FormatBytes(totalBefore)} → {FlowZip.Models.FileEntryItem.FormatBytes(totalAfter)}（节省 {savedPct:F1}%）";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { StatusText.Text = "压制失败"; System.Windows.MessageBox.Show(ex.Message, "顺压音视频工坊", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async Task RunVideoPresetAsync(string preset, string label)
    {
        var videos = _files.Where(FileClassifier.IsMedia).ToList();
        if (videos.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加视频/音频文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(videos[0]) ?? Environment.CurrentDirectory, "FlowZip_MediaOut");
        StatusText.Text = $"正在执行 {label} ({videos.Count} 个文件)...";
        try
        {
            foreach (string v in videos)
                await MediaConverterService.RunFfmpegConvertAsync(v, outDir, preset);
            StatusText.Text = $"✅ {label}完成！输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { StatusText.Text = "FFmpeg 转换失败"; System.Windows.MessageBox.Show(ex.Message, "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnExtractMp3Click(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("mp3", "提取 MP3");
    private async void OnConvertGifClick(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("gif", "视频转 GIF");
    private async void OnCompressMp4Click(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("mp4", "压缩 MP4");

    private async void OnLosslessMuteClick(object sender, RoutedEventArgs e) => await RunLosslessMediaOpAsync(muteAudio: true, rotateDegrees: 0, "无损去音轨");
    private async void OnLosslessRotateClick(object sender, RoutedEventArgs e) => await RunLosslessMediaOpAsync(muteAudio: false, rotateDegrees: 90, "无损旋转 90°");

    private async Task RunLosslessMediaOpAsync(bool muteAudio, int rotateDegrees, string label)
    {
        var videos = _files.Where(FileClassifier.IsMedia).ToList();
        if (videos.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加视频文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(videos[0]) ?? Environment.CurrentDirectory, "FlowZip_Lossless");
        var ct = ResetFfmpegToken();
        StatusText.Text = $"正在执行 {label} ({videos.Count} 个文件)...";
        try
        {
            foreach (string v in videos)
                await MediaConverterService.LosslessMuteOrRotateAsync(v, outDir, muteAudio, rotateDegrees, ct);
            StatusText.Text = $"✅ {label}完成！输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { StatusText.Text = "处理失败"; System.Windows.MessageBox.Show(ex.Message, "顺压音视频工坊", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ==================== 3. PDF & Docs Workshop ====================
    private async void OnMergeMultiplePdfsClick(object sender, RoutedEventArgs e)
    {
        var pdfs = _files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pdfs.Count < 2)
        {
            System.Windows.MessageBox.Show("请先向左侧列表添加至少 2 个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存合并后的 PDF",
            InitialDirectory = Path.GetDirectoryName(pdfs[0]) ?? Environment.CurrentDirectory,
            FileName = "顺压合并文档.pdf",
            Filter = "PDF 文档 (*.pdf)|*.pdf"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await Task.Run(() => PdfToolsService.MergePdfs(pdfs, dlg.FileName));
            StatusText.Text = $"✅ 已合并 {pdfs.Count} 个 PDF：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"PDF 合并失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnExtractPdfPagesClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null) { System.Windows.MessageBox.Show("请先添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string range = PdfPageRangeBox.Text.Trim();
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存提取后的 PDF",
            InitialDirectory = Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory,
            FileName = $"{Path.GetFileNameWithoutExtension(pdf)}_pages.pdf",
            Filter = "PDF 文档 (*.pdf)|*.pdf"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await Task.Run(() => PdfToolsService.ExtractPages(pdf, range, dlg.FileName));
            StatusText.Text = $"✅ 已按页码 ({range}) 提取 PDF：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"提取失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnSplitPdfSingleClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null) { System.Windows.MessageBox.Show("请先添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string outDir = Path.Combine(Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(pdf)}_拆分");
        try
        {
            int pages = await Task.Run(() => PdfToolsService.SplitToSinglePages(pdf, outDir));
            StatusText.Text = $"✅ 已拆分为 {pages} 个单页 PDF：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"拆分失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnRotatePdfClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null) { System.Windows.MessageBox.Show("请先添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string outPath = Path.Combine(Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(pdf)}_rot90.pdf");
        try
        {
            await Task.Run(() => PdfToolsService.RotateAllPages(pdf, 90, outPath));
            StatusText.Text = $"✅ 已全页顺时针旋转 90°：{outPath}";
            Process.Start("explorer.exe", $"/select,\"{outPath}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"旋转失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnPdfWatermarkClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null) { System.Windows.MessageBox.Show("请先添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string wm = PdfWatermarkBox.Text.Trim();
        if (string.IsNullOrEmpty(wm)) return;
        string outPath = Path.Combine(Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(pdf)}_watermark.pdf");
        try
        {
            await Task.Run(() => PdfToolsService.AddWatermark(pdf, wm, outPath));
            StatusText.Text = $"✅ 水印已添加：{outPath}";
            Process.Start("explorer.exe", $"/select,\"{outPath}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"添加水印失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnPdfEncryptClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null) { System.Windows.MessageBox.Show("请先添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string pwd = PdfPasswordBox.Text.Trim();
        if (string.IsNullOrEmpty(pwd)) { System.Windows.MessageBox.Show("请输入 PDF 加密密码。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        string outPath = Path.Combine(Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(pdf)}_locked.pdf");
        try
        {
            await Task.Run(() => PdfToolsService.EncryptPdf(pdf, pwd, outPath));
            StatusText.Text = $"✅ PDF 已加密：{outPath}";
            Process.Start("explorer.exe", $"/select,\"{outPath}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"PDF 加密失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnCsvToJsonClick(object sender, RoutedEventArgs e)
    {
        var csvs = _files.Where(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).ToList();
        if (csvs.Count == 0) { System.Windows.MessageBox.Show("请先添加至少一个 .csv 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try
        {
            string lastOut = "";
            await Task.Run(() =>
            {
                foreach (string c in csvs)
                {
                    lastOut = Path.ChangeExtension(c, ".json");
                    FileOpsService.ConvertCsvToJson(c, lastOut);
                }
            });
            StatusText.Text = $"✅ 已转换 {csvs.Count} 个 CSV 为 JSON：{lastOut}";
            Process.Start("explorer.exe", $"/select,\"{lastOut}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"CSV 转 JSON 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnMergeCsvClick(object sender, RoutedEventArgs e)
    {
        var csvs = _files.Where(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).ToList();
        if (csvs.Count < 2) { System.Windows.MessageBox.Show("请先添加至少 2 个 .csv 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存合并后的 CSV",
            InitialDirectory = Path.GetDirectoryName(csvs[0]) ?? Environment.CurrentDirectory,
            FileName = "顺压合并表格.csv",
            Filter = "CSV 表格 (*.csv)|*.csv"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            int rows = await Task.Run(() => FileOpsService.MergeCsvFiles(csvs, dlg.FileName));
            StatusText.Text = $"✅ 已合并 {csvs.Count} 个 CSV（共 {rows} 行数据）：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"CSV 合并失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnGbkToUtf8Click(object sender, RoutedEventArgs e)
    {
        if (_files.Count == 0) { System.Windows.MessageBox.Show("请先添加文本或代码文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try
        {
            int converted = await Task.Run(() => FileOpsService.BatchConvertGbkToUtf8(_files.ToList()));
            StatusText.Text = $"✅ 编码扫描完成：已将 {converted} 个 GBK 文件无损转为 UTF-8（其余已是 UTF-8）。";
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"编码转换失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
