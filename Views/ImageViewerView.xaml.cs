using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FlowZip.Models;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class ImageViewerView : UserControl, IDisposable
{
    private readonly List<string> _playlist;
    private readonly Func<int, string>? _archiveResolver;
    private readonly string _bookKey;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, BitmapSource> _preloadCache = new();
    private readonly DispatcherTimer _slideshowTimer;
    private DispatcherTimer? _gifTimer;
    private List<(BitmapSource Frame, int DelayMs)>? _gifFrames;
    private int _gifFrameIndex;
    private CancellationTokenSource? _pageLoadCts;

    private int _currentIndex;
    private string _currentLocalPath = string.Empty;
    private BitmapSource? _currentBitmap;
    private Bitmap? _editableBitmap; // Held when user performs WPS-style local edits

    private bool _dualPageMode;
    private bool _rightToLeft;
    private bool _isFullscreen;
    private bool _checkerEnabled = true;

    private double _zoom = 1.0;
    private double _flipX = 1.0;
    private double _angle = 0.0;
    private bool _isDragging;
    private System.Windows.Point _dragStart;
    private double _origTransX;
    private double _origTransY;

    public event Action<string>? TitleChanged;

    public ImageViewerView(string filePath)
    {
        InitializeComponent();
        _playlist = BuildSiblingImageList(filePath);
        _bookKey = Path.GetDirectoryName(filePath) ?? filePath;
        _currentIndex = Math.Max(0, _playlist.FindIndex(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase)));
        _slideshowTimer = CreateSlideshowTimer();
        BrightnessSlider.ValueChanged += (_, e) => BrightnessValText.Text = ((int)e.NewValue).ToString();
        LoadCurrentPage();
        Loaded += (_, _) => Focus();
    }

    public ImageViewerView(List<string> displayNames, int startIndex, Func<int, string> archiveResolver, string? bookKey = null)
    {
        InitializeComponent();
        _playlist = displayNames;
        _archiveResolver = archiveResolver;
        _bookKey = bookKey ?? (displayNames.FirstOrDefault() ?? "archive");

        int saved = SettingsService.GetReadingIndex(_bookKey);
        int effectiveStart = (startIndex == 0 && saved > 0 && saved < displayNames.Count) ? saved : startIndex;
        _currentIndex = Math.Clamp(effectiveStart, 0, Math.Max(0, displayNames.Count - 1));

        _slideshowTimer = CreateSlideshowTimer();
        BrightnessSlider.ValueChanged += (_, e) => BrightnessValText.Text = ((int)e.NewValue).ToString();
        LoadCurrentPage();
        Loaded += (_, _) => Focus();
    }

    private DispatcherTimer CreateSlideshowTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        t.Tick += (_, _) => StepPage(1);
        return t;
    }

    private static List<string> BuildSiblingImageList(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var list = Directory.EnumerateFiles(dir)
                    .Where(FileClassifier.IsImage)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (list.Count > 0) return list;
            }
        }
        catch { }
        return new List<string> { filePath };
    }

    private string ResolveLocalPath(int idx) =>
        _archiveResolver != null ? _archiveResolver(idx) : _playlist[idx];

    private BitmapSource LoadBitmap(int idx, out string localPath)
    {
        localPath = ResolveLocalPath(idx);
        if (_preloadCache.TryGetValue(idx, out var cached))
            return cached;

        BitmapSource bmp = DecodeBitmapWithFallback(localPath);

        // Strict 3-frame sliding cache [cur-1, cur, cur+1] to keep memory footprint minimal
        int anchor = Volatile.Read(ref _currentIndex);
        foreach (int oldKey in _preloadCache.Keys)
        {
            if (Math.Abs(oldKey - anchor) > 1)
                _preloadCache.TryRemove(oldKey, out _);
        }
        _preloadCache[idx] = bmp;
        return bmp;
    }

    private static BitmapSource DecodeBitmapWithFallback(string localPath)
    {
        string ext = Path.GetExtension(localPath).ToLowerInvariant();
        if (ext is ".webp" or ".tga" or ".pbm" or ".qoi")
            return DecodeViaImageSharp(localPath);

        try
        {
            var bmp = new BitmapImage();
            using (var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
            }
            return bmp;
        }
        catch
        {
            return DecodeViaImageSharp(localPath);
        }
    }

    private static BitmapSource ImageSharpToBitmapSource(SixLabors.ImageSharp.Image img)
    {
        using var ms = new MemoryStream();
        img.Save(ms, new SixLabors.ImageSharp.Formats.Bmp.BmpEncoder { BitsPerPixel = SixLabors.ImageSharp.Formats.Bmp.BmpBitsPerPixel.Pixel32 });
        ms.Position = 0;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource DecodeViaImageSharp(string localPath)
    {
        using var img = SixLabors.ImageSharp.Image.Load(localPath);
        return ImageSharpToBitmapSource(img);
    }

    private void StopGifAnimation()
    {
        if (_gifTimer != null)
        {
            _gifTimer.Stop();
            _gifTimer = null;
        }
        _gifFrames = null;
        _gifFrameIndex = 0;
    }

    private async Task TryStartAnimatedGifAsync(string gifPath, CancellationToken ct)
    {
        try
        {
            var frames = await Task.Run(() =>
            {
                using var img = SixLabors.ImageSharp.Image.Load(gifPath);
                if (img.Frames.Count <= 1) return null;

                int limit = Math.Min(img.Frames.Count, 300);
                var list = new List<(BitmapSource Frame, int DelayMs)>(limit);
                for (int i = 0; i < limit; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    using var clone = img.Frames.CloneFrame(i);
                    var bmp = ImageSharpToBitmapSource(clone);
                    int delayCs = img.Frames[i].Metadata.GetFormatMetadata(SixLabors.ImageSharp.Formats.Gif.GifFormat.Instance).FrameDelay;
                    int delayMs = Math.Clamp(delayCs > 0 ? delayCs * 10 : 100, 20, 2000);
                    list.Add((bmp, delayMs));
                }
                return list;
            }, ct);

            if (ct.IsCancellationRequested || frames == null || frames.Count <= 1 || _currentLocalPath != gifPath) return;

            _gifFrames = frames;
            _gifFrameIndex = 0;
            _gifTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(frames[0].DelayMs) };
            _gifTimer.Tick += (_, _) =>
            {
                if (_gifFrames == null || _gifFrames.Count == 0 || _editableBitmap != null) return;
                _gifFrameIndex = (_gifFrameIndex + 1) % _gifFrames.Count;
                var (frame, delayMs) = _gifFrames[_gifFrameIndex];
                MainImage.Source = frame;
                _currentBitmap = frame;
                if (_gifTimer != null)
                    _gifTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
            };
            _gifTimer.Start();
            MetaInfoText.Text += $"  ·  🎞️ 动态 GIF ({frames.Count} 帧)";
        }
        catch { }
    }

    private async void LoadCurrentPage()
    {
        if (_playlist.Count == 0) return;

        _pageLoadCts?.Cancel();
        _pageLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _pageLoadCts = cts;
        var ct = cts.Token;

        _editableBitmap?.Dispose();
        _editableBitmap = null;
        StopGifAnimation();
        BrightnessSlider.Value = 0;

        int curIdx = _currentIndex;
        int secondIdx = curIdx + 1;
        bool showSecond = _dualPageMode && secondIdx < _playlist.Count;

        try
        {
            ErrorText.Visibility = Visibility.Collapsed;
            PagesContainer.Visibility = Visibility.Visible;

            var loaded = await FlowScheduler.RunInteractiveAsync(() =>
            {
                var b1 = LoadBitmap(curIdx, out string p1);
                BitmapSource? b2 = showSecond ? LoadBitmap(secondIdx, out _) : null;
                long size = File.Exists(p1) ? new FileInfo(p1).Length : 0;
                return (b1, b2, p1, size);
            }, ct);

            if (ct.IsCancellationRequested) return;

            _currentLocalPath = loaded.p1;
            _currentBitmap = loaded.b1;

            if (showSecond && loaded.b2 != null)
            {
                MainImage.Source = _rightToLeft ? loaded.b2 : loaded.b1;
                SecondImage.Source = _rightToLeft ? loaded.b1 : loaded.b2;
                SecondImage.Visibility = Visibility.Visible;
            }
            else
            {
                MainImage.Source = loaded.b1;
                SecondImage.Source = null;
                SecondImage.Visibility = Visibility.Collapsed;
            }

            ResetTransform();
            SettingsService.SaveReadingIndex(_bookKey, curIdx);

            string displayName = Path.GetFileName(_playlist[curIdx]);
            string pageText = showSecond ? $"{curIdx + 1}-{secondIdx + 1}/{_playlist.Count}" : $"{curIdx + 1}/{_playlist.Count}";
            FileNameText.Text = pageText;
            MetaInfoText.Text = $"{displayName}  ·  {FileEntryItem.FormatBytes(loaded.size)}  ·  {loaded.b1.PixelWidth}×{loaded.b1.PixelHeight}";
            GifSplitBtn.Visibility = Path.GetExtension(_currentLocalPath).Equals(".gif", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
            TitleChanged?.Invoke(displayName);

            if (!showSecond && Path.GetExtension(_currentLocalPath).Equals(".gif", StringComparison.OrdinalIgnoreCase))
                _ = TryStartAnimatedGifAsync(_currentLocalPath, ct);

            PreloadNextPagesAsync(curIdx + (_dualPageMode ? 2 : 1), ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            PagesContainer.Visibility = Visibility.Collapsed;
            ErrorText.Text = $"无法加载图片：{ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void PreloadNextPagesAsync(int startIdx, CancellationToken ct)
    {
        if (startIdx < 0 || startIdx >= _playlist.Count || _preloadCache.ContainsKey(startIdx)) return;
        _ = FlowScheduler.RunPrefetchAsync(() =>
        {
            try { LoadBitmap(startIdx, out _); } catch { }
        }, ct);
    }

    // ==================== WPS-Style Local Editing Tools ====================
    private Bitmap EnsureEditableBitmap()
    {
        if (_editableBitmap != null) return _editableBitmap;
        using var fs = new FileStream(_currentLocalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var orig = new Bitmap(fs);
        _editableBitmap = new Bitmap(orig.Width, orig.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(_editableBitmap);
        g.DrawImage(orig, 0, 0, orig.Width, orig.Height);
        return _editableBitmap;
    }

    private void CommitEditedBitmap(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        var src = new BitmapImage();
        src.BeginInit();
        src.CacheOption = BitmapCacheOption.OnLoad;
        src.StreamSource = ms;
        src.EndInit();
        src.Freeze();
        _currentBitmap = src;
        MainImage.Source = src;
        MetaInfoText.Text = $"[已编辑未保存]  ·  {bmp.Width}×{bmp.Height}";
    }

    private void OnToggleEditDrawerClick(object sender, RoutedEventArgs e)
    {
        EditDrawer.Visibility = EditDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTrimBorderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var src = EnsureEditableBitmap();
            var trimmed = MediaConverterService.TrimImageBorders(src);
            _editableBitmap?.Dispose();
            _editableBitmap = trimmed;
            CommitEditedBitmap(_editableBitmap);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"裁边失败：{ex.Message}", "顺压看图", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnSplitGifClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentLocalPath) || !File.Exists(_currentLocalPath)) return;
        try
        {
            string outDir = Path.Combine(Path.GetDirectoryName(_currentLocalPath) ?? Environment.CurrentDirectory,
                $"{Path.GetFileNameWithoutExtension(_currentLocalPath)}_GIF帧");
            int count = MediaConverterService.SplitGifFrames(_currentLocalPath, outDir);
            System.Windows.MessageBox.Show($"🎞️ 已拆出 {count} 帧 PNG：\n{outDir}", "顺压看图", MessageBoxButton.OK, MessageBoxImage.Information);
            System.Diagnostics.Process.Start("explorer.exe", outDir);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"GIF 拆帧失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnCropSquareClick(object sender, RoutedEventArgs e) => CropToAspect(1.0);
    private void OnCropWideClick(object sender, RoutedEventArgs e) => CropToAspect(16.0 / 9.0);

    private void CropToAspect(double targetRatio)
    {
        try
        {
            var src = EnsureEditableBitmap();
            double curRatio = (double)src.Width / src.Height;
            int w = src.Width, h = src.Height;
            if (curRatio > targetRatio) w = (int)(h * targetRatio);
            else h = (int)(w / targetRatio);

            int x = (src.Width - w) / 2;
            int y = (src.Height - h) / 2;
            var cropped = src.Clone(new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h)), src.PixelFormat);
            _editableBitmap?.Dispose();
            _editableBitmap = cropped;
            CommitEditedBitmap(_editableBitmap);
        }
        catch { }
    }

    private void OnMosaicClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var src = EnsureEditableBitmap();
            int block = Math.Max(10, Math.Min(src.Width, src.Height) / 36);
            int smallW = Math.Max(1, src.Width / block);
            int smallH = Math.Max(1, src.Height / block);
            using var small = new Bitmap(smallW, smallH);
            using (var gs = Graphics.FromImage(small))
            {
                gs.InterpolationMode = InterpolationMode.Bilinear;
                gs.DrawImage(src, 0, 0, smallW, smallH);
            }
            var mosaic = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var gm = Graphics.FromImage(mosaic))
            {
                gm.InterpolationMode = InterpolationMode.NearestNeighbor;
                gm.PixelOffsetMode = PixelOffsetMode.Half;
                gm.DrawImage(small, 0, 0, src.Width, src.Height);
            }
            _editableBitmap?.Dispose();
            _editableBitmap = mosaic;
            CommitEditedBitmap(_editableBitmap);
        }
        catch { }
    }

    private void OnGrayscaleClick(object sender, RoutedEventArgs e) => ApplyColorMatrix(new ColorMatrix(new[]
    {
        new float[] {0.3f, 0.3f, 0.3f, 0, 0},
        new float[] {0.59f, 0.59f, 0.59f, 0, 0},
        new float[] {0.11f, 0.11f, 0.11f, 0, 0},
        new float[] {0, 0, 0, 1, 0},
        new float[] {0, 0, 0, 0, 1}
    }));

    private void OnInvertClick(object sender, RoutedEventArgs e) => ApplyColorMatrix(new ColorMatrix(new[]
    {
        new float[] {-1, 0, 0, 0, 0},
        new float[] {0, -1, 0, 0, 0},
        new float[] {0, 0, -1, 0, 0},
        new float[] {0, 0, 0, 1, 0},
        new float[] {1, 1, 1, 0, 1}
    }));

    private void OnApplyBrightnessClick(object sender, RoutedEventArgs e)
    {
        float b = (float)(BrightnessSlider.Value / 100.0);
        ApplyColorMatrix(new ColorMatrix(new[]
        {
            new float[] {1, 0, 0, 0, 0},
            new float[] {0, 1, 0, 0, 0},
            new float[] {0, 0, 1, 0, 0},
            new float[] {0, 0, 0, 1, 0},
            new float[] {b, b, b, 0, 1}
        }));
    }

    private void ApplyColorMatrix(ColorMatrix cm)
    {
        try
        {
            var src = EnsureEditableBitmap();
            var dst = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            _editableBitmap?.Dispose();
            _editableBitmap = dst;
            CommitEditedBitmap(_editableBitmap);
        }
        catch { }
    }

    private void OnApplyWatermarkClick(object sender, RoutedEventArgs e)
    {
        string text = WatermarkBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var bmp = EnsureEditableBitmap();
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float fontSize = Math.Max(18, bmp.Width / 28f);
                using var font = new Font("Microsoft YaHei UI", fontSize, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
                var sz = g.MeasureString(text, font);
                float x = bmp.Width - sz.Width - fontSize * 0.8f;
                float y = bmp.Height - sz.Height - fontSize * 0.6f;
                using var sh = new SolidBrush(System.Drawing.Color.FromArgb(120, 0, 0, 0));
                using var br = new SolidBrush(System.Drawing.Color.FromArgb(190, 255, 255, 255));
                g.DrawString(text, font, sh, x + 2, y + 2);
                g.DrawString(text, font, br, x, y);
            }
            CommitEditedBitmap(bmp);
        }
        catch { }
    }

    private void OnRevertEditsClick(object sender, RoutedEventArgs e) => LoadCurrentPage();

    private async void OnOcrClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentLocalPath) || !File.Exists(_currentLocalPath)) return;
        OcrBtn.IsEnabled = false;
        OcrBtn.Content = "⏳ 识别中...";
        try
        {
            string text = await OcrAndExifService.RecognizeTextOfflineAsync(_currentLocalPath);
            if (string.IsNullOrWhiteSpace(text))
            {
                System.Windows.MessageBox.Show("未在当前图片中识别到文字。", "顺压离线 OCR", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                System.Windows.Clipboard.SetText(text);
                System.Windows.MessageBox.Show($"✅ 已识别并自动复制到剪贴板：\n\n{text}", "顺压离线 OCR 提字结果", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"离线 OCR 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            OcrBtn.Content = "🔤 识图提字";
            OcrBtn.IsEnabled = true;
        }
    }

    private void OnExifClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentLocalPath) || !File.Exists(_currentLocalPath)) return;
        try
        {
            string summary = OcrAndExifService.ReadExifSummary(_currentLocalPath);
            System.Windows.MessageBox.Show(summary, "图片 EXIF 与元数据详情", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"读取 EXIF 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnPrintClick(object sender, RoutedEventArgs e)
    {
        if (_currentBitmap == null) return;
        var dlg = new System.Windows.Controls.PrintDialog();
        if (dlg.ShowDialog() == true)
        {
            var img = new System.Windows.Controls.Image { Source = _currentBitmap, Stretch = Stretch.Uniform };
            img.Measure(new System.Windows.Size(dlg.PrintableAreaWidth, dlg.PrintableAreaHeight));
            img.Arrange(new Rect(new System.Windows.Point(0, 0), img.DesiredSize));
            dlg.PrintVisual(img, Path.GetFileName(_currentLocalPath));
        }
    }

    private void OnCopyImageClick(object sender, RoutedEventArgs e)
    {
        if (_currentBitmap != null)
            System.Windows.Clipboard.SetImage(_currentBitmap);
    }

    private void OnQuickCompressClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentLocalPath) || !File.Exists(_currentLocalPath)) return;
        try
        {
            string dir = Path.GetDirectoryName(_currentLocalPath) ?? Environment.CurrentDirectory;
            string outPath = MediaConverterService.ConvertImage(_currentLocalPath, dir, "jpg", jpegQuality: 78);
            System.Windows.MessageBox.Show($"已无损去 EXIF 并压缩为 JPG：\n{outPath}", "顺压看图", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"压缩失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnDeleteImageClick(object sender, RoutedEventArgs e)
    {
        if (_archiveResolver != null || !File.Exists(_currentLocalPath)) return;
        var res = System.Windows.MessageBox.Show($"确定将「{Path.GetFileName(_currentLocalPath)}」移入回收站吗？", "顺压看图", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            DiskAnalyzerService.MoveToRecycleBin(_currentLocalPath);
            _playlist.RemoveAt(_currentIndex);
            _preloadCache.Clear();
            if (_playlist.Count == 0)
            {
                MainImage.Source = null;
                FileNameText.Text = "0/0";
            }
            else
            {
                _currentIndex = Math.Min(_currentIndex, _playlist.Count - 1);
                LoadCurrentPage();
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"删除失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnToggleCheckerClick(object sender, RoutedEventArgs e)
    {
        _checkerEnabled = !_checkerEnabled;
        CanvasHost.Background = _checkerEnabled
            ? (System.Windows.Media.Brush)FindResource("CheckerboardBrush")
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(10, 12, 16));
        CheckerBtn.Content = _checkerEnabled ? "🏁 透明底: 开" : "⬛ 透明底: 关";
    }

    private void OnTogglePinClick(object sender, RoutedEventArgs e)
    {
        var win = Window.GetWindow(this);
        if (win == null) return;
        win.Topmost = !win.Topmost;
        PinBtn.Content = win.Topmost ? "📌 已置顶" : "📌 置顶";
    }

    // ==================== Navigation & Transform ====================
    private void ResetTransform()
    {
        _zoom = 1.0; _flipX = 1.0; _angle = 0.0;
        ImgTranslate.X = 0; ImgTranslate.Y = 0;
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        ImgScale.ScaleX = _zoom * _flipX;
        ImgScale.ScaleY = _zoom;
        ImgRotate.Angle = _angle;
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
    }

    private void StepPage(int direction)
    {
        if (_playlist.Count <= 1) return;
        int step = (_dualPageMode ? 2 : 1) * direction;
        _currentIndex = (_currentIndex + step + _playlist.Count) % _playlist.Count;
        LoadCurrentPage();
    }

    private void OnPrevClick(object sender, RoutedEventArgs e) => StepPage(_rightToLeft ? 1 : -1);
    private void OnNextClick(object sender, RoutedEventArgs e) => StepPage(_rightToLeft ? -1 : 1);

    private void OnToggleDualPageClick(object sender, RoutedEventArgs e)
    {
        _dualPageMode = !_dualPageMode;
        DualPageBtn.Content = _dualPageMode ? "📖 双页" : "📖 单页";
        LoadCurrentPage();
    }

    private void OnToggleDirectionClick(object sender, RoutedEventArgs e)
    {
        _rightToLeft = !_rightToLeft;
        DirectionBtn.Content = _rightToLeft ? "日漫 右→左" : "左→右";
        LoadCurrentPage();
    }

    private void OnToggleSlideshowClick(object sender, RoutedEventArgs e)
    {
        if (_slideshowTimer.IsEnabled) { _slideshowTimer.Stop(); SlideshowBtn.Content = "▶"; }
        else { _slideshowTimer.Start(); SlideshowBtn.Content = "⏸"; }
    }

    private void OnToggleFullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        _isFullscreen = !_isFullscreen;
        if (Window.GetWindow(this) is MainWindow mainWin)
            mainWin.SetTrueFullscreen(_isFullscreen);

        if (_isFullscreen)
        {
            TopToolbar.Visibility = Visibility.Collapsed;
            BottomBar.Visibility = Visibility.Collapsed;
            EditDrawer.Visibility = Visibility.Collapsed;
        }
        else
        {
            TopToolbar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

    private void OnSetWallpaperClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentLocalPath) || !File.Exists(_currentLocalPath)) return;
        try
        {
            string bmpPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip", "wallpaper.bmp");
            Directory.CreateDirectory(Path.GetDirectoryName(bmpPath)!);
            using (var img = System.Drawing.Image.FromFile(_currentLocalPath))
                img.Save(bmpPath, ImageFormat.Bmp);
            SystemParametersInfo(20, 0, bmpPath, 0x01 | 0x02);
            System.Windows.MessageBox.Show("✅ 已设为 Windows 桌面壁纸！", "顺压看图", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"设置壁纸失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e) { _zoom = Math.Min(8.0, _zoom * 1.25); ApplyTransform(); }
    private void OnZoomOutClick(object sender, RoutedEventArgs e) { _zoom = Math.Max(0.1, _zoom / 1.25); ApplyTransform(); }
    private void OnFitClick(object sender, RoutedEventArgs e) => ResetTransform();

    private void OnActualSizeClick(object sender, RoutedEventArgs e)
    {
        if (_currentBitmap == null || CanvasHost.ActualWidth <= 0 || CanvasHost.ActualHeight <= 0) return;
        double fitScale = Math.Min(CanvasHost.ActualWidth / _currentBitmap.PixelWidth, CanvasHost.ActualHeight / _currentBitmap.PixelHeight);
        if (fitScale > 0)
        {
            _zoom = Math.Clamp(1.0 / fitScale, 0.1, 8.0);
            ImgTranslate.X = 0; ImgTranslate.Y = 0;
            ApplyTransform();
        }
    }

    private void OnRotateLeftClick(object sender, RoutedEventArgs e) { _angle = (_angle - 90) % 360; ApplyTransform(); }
    private void OnRotateRightClick(object sender, RoutedEventArgs e) { _angle = (_angle + 90) % 360; ApplyTransform(); }
    private void OnFlipClick(object sender, RoutedEventArgs e) { _flipX = -_flipX; ApplyTransform(); }

    private void OnSaveAsClick(object sender, RoutedEventArgs e)
    {
        if (_currentBitmap == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存 / 转换图片格式",
            FileName = Path.GetFileNameWithoutExtension(_currentLocalPath),
            Filter = "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg)|*.jpg|BMP 位图 (*.bmp)|*.bmp|ICO 图标 (*.ico)|*.ico"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            string ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
            if (_editableBitmap != null)
            {
                string tmp = Path.Combine(Path.GetTempPath(), $"flowzip_edit_{Guid.NewGuid():N}.png");
                _editableBitmap.Save(tmp, ImageFormat.Png);
                string dir = Path.GetDirectoryName(dlg.FileName) ?? Environment.CurrentDirectory;
                string saved = MediaConverterService.ConvertImage(tmp, dir, ext, 92);
                File.Delete(tmp);
                if (!string.Equals(saved, dlg.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                    File.Move(saved, dlg.FileName);
                }
            }
            else
            {
                string dir = Path.GetDirectoryName(dlg.FileName) ?? Environment.CurrentDirectory;
                string saved = MediaConverterService.ConvertImage(_currentLocalPath, dir, ext, 92);
                if (!string.Equals(saved, dlg.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                    File.Move(saved, dlg.FileName);
                }
            }
            System.Windows.MessageBox.Show($"已保存到：\n{dlg.FileName}", "顺压看图", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"保存失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Pointer-anchored smooth zoom (WPS Photo / Photoshop feel)
        double oldZoom = _zoom;
        double factor = e.Delta > 0 ? 1.15 : 1 / 1.15;
        double newZoom = Math.Clamp(oldZoom * factor, 0.1, 8.0);
        if (Math.Abs(newZoom - oldZoom) < 0.0001) return;

        var pos = e.GetPosition(CanvasHost);
        double cx = CanvasHost.ActualWidth / 2.0;
        double cy = CanvasHost.ActualHeight / 2.0;
        double dx = pos.X - cx - ImgTranslate.X;
        double dy = pos.Y - cy - ImgTranslate.Y;
        double ratio = newZoom / oldZoom;

        ImgTranslate.X -= dx * (ratio - 1.0);
        ImgTranslate.Y -= dy * (ratio - 1.0);
        _zoom = newZoom;
        ApplyTransform();
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        if (e.ClickCount == 2) { ResetTransform(); return; }
        _isDragging = true;
        _dragStart = e.GetPosition(CanvasHost);
        _origTransX = ImgTranslate.X;
        _origTransY = ImgTranslate.Y;
        CanvasHost.CaptureMouse();
    }

    private void OnCanvasMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        var cur = e.GetPosition(CanvasHost);
        ImgTranslate.X = _origTransX + (cur.X - _dragStart.X);
        ImgTranslate.Y = _origTransY + (cur.Y - _dragStart.Y);
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        CanvasHost.ReleaseMouseCapture();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (WatermarkBox.IsFocused) return;
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.C) { OnCopyImageClick(sender, e); e.Handled = true; return; }
            if (e.Key == Key.S) { OnSaveAsClick(sender, e); e.Handled = true; return; }
        }
        switch (e.Key)
        {
            case Key.Left: StepPage(_rightToLeft ? 1 : -1); e.Handled = true; break;
            case Key.Right or Key.Space: StepPage(_rightToLeft ? -1 : 1); e.Handled = true; break;
            case Key.Delete: OnDeleteImageClick(sender, e); e.Handled = true; break;
            case Key.D: OnToggleDualPageClick(sender, e); e.Handled = true; break;
            case Key.F11: ToggleFullscreen(); e.Handled = true; break;
            case Key.Escape when _isFullscreen: ToggleFullscreen(); e.Handled = true; break;
            case Key.OemPlus or Key.Add: OnZoomInClick(sender, e); e.Handled = true; break;
            case Key.OemMinus or Key.Subtract: OnZoomOutClick(sender, e); e.Handled = true; break;
            case Key.D0 or Key.NumPad0: ResetTransform(); e.Handled = true; break;
            case Key.R: OnRotateRightClick(sender, e); e.Handled = true; break;
        }
    }

    public void Dispose()
    {
        _pageLoadCts?.Cancel();
        _pageLoadCts?.Dispose();
        _pageLoadCts = null;
        StopGifAnimation();
        _slideshowTimer.Stop();
        _preloadCache.Clear();
        _editableBitmap?.Dispose();
    }
}
