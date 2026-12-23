using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class ConverterView : UserControl
{
    private readonly ObservableCollection<string> _files = new();

    public ConverterView(IEnumerable<string>? initialFiles = null)
    {
        InitializeComponent();
        FilesListBox.ItemsSource = _files;
        if (initialFiles != null)
        {
            foreach (var f in initialFiles.Where(File.Exists))
                _files.Add(f);
        }
        RefreshFfmpegStatus();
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
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要转换的图片或视频", Multiselect = true };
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

    private async void OnSmartCompressAllClick(object sender, RoutedEventArgs e)
    {
        var targets = _files.Where(f => FileClassifier.IsImage(f) || FileClassifier.IsMedia(f)).ToList();
        if (targets.Count == 0)
        {
            System.Windows.MessageBox.Show("请先添加图片、视频或音乐文件到左侧列表。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var level = (MediaConverterService.CompressionLevelPreset)Math.Clamp(CompressLevelBox.SelectedIndex, 0, 3);
        string outDir = Path.Combine(Path.GetDirectoryName(targets[0]) ?? Environment.CurrentDirectory, "FlowZip_Compressed");
        StatusText.Text = $"正在高质量压缩 {targets.Count} 个媒体文件...";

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
            StatusText.Text = $"✅ 压缩完成！{FlowZip.Models.FileEntryItem.FormatBytes(totalBefore)} → {FlowZip.Models.FileEntryItem.FormatBytes(totalAfter)}（节省 {savedPct:F1}%）";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex)
        {
            StatusText.Text = "压缩失败";
            System.Windows.MessageBox.Show(ex.Message, "顺压媒体压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnConvertImagesClick(object sender, RoutedEventArgs e)
    {
        var imgs = _files.Where(FileClassifier.IsImage).ToList();
        if (imgs.Count == 0)
        {
            System.Windows.MessageBox.Show("列表中没有可转换的图片文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string fmt = ImageFormatBox.SelectedIndex switch
        {
            0 => "jpg",
            1 => "png",
            2 => "ico",
            _ => "bmp"
        };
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
        catch (Exception ex)
        {
            StatusText.Text = "转换失败";
            System.Windows.MessageBox.Show($"图片转换失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"合并 PDF 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task RunVideoPresetAsync(string preset, string label) => RunVideoPresetCoreAsync(preset, label);

    private async Task RunVideoPresetCoreAsync(string preset, string label)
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

            StatusText.Text = $"{label}完成！输出目录：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex)
        {
            StatusText.Text = "FFmpeg 转换失败";
            System.Windows.MessageBox.Show(ex.Message, "顺压 FlowZip", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnExtractMp3Click(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("mp3", "提取 MP3");
    private async void OnConvertGifClick(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("gif", "视频转 GIF");
    private async void OnCompressMp4Click(object sender, RoutedEventArgs e) => await RunVideoPresetAsync("mp4", "压缩 MP4");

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
            StatusText.Text = $"已合并 {pdfs.Count} 个 PDF：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"PDF 合并失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnExtractPdfPagesClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null)
        {
            System.Windows.MessageBox.Show("请先向左侧列表添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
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
            StatusText.Text = $"已按页码 ({range}) 提取 PDF：{dlg.FileName}";
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"提取失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void OnSplitPdfSingleClick(object sender, RoutedEventArgs e)
    {
        string? pdf = _files.FirstOrDefault(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf == null)
        {
            System.Windows.MessageBox.Show("请先向左侧列表添加一个 PDF 文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string outDir = Path.Combine(Path.GetDirectoryName(pdf) ?? Environment.CurrentDirectory, $"{Path.GetFileNameWithoutExtension(pdf)}_拆分");
        try
        {
            int pages = await Task.Run(() => PdfToolsService.SplitToSinglePages(pdf, outDir));
            StatusText.Text = $"已拆分为 {pages} 个单页 PDF：{outDir}";
            Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show($"拆分失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
