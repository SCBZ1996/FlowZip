using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class MediaPlayerView : UserControl, IDisposable
{
    private record SubtitleCue(TimeSpan Start, TimeSpan End, string Text);

    private readonly List<string> _playlist;
    private int _currentIndex;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _idleHideTimer;
    private readonly DispatcherTimer _clickTimer;

    private bool _isPlaying;
    private bool _isSeeking;
    private bool _isMuted;
    private bool _isFullscreen;
    private double _totalDurationSec;
    private double _currentSeekSec;
    private long _lastScrubApplyMs;
    private long _ignoreTimerUntilMs;

    private readonly double[] _speeds = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0 };
    private int _speedIndex = 2;
    private int _aspectMode; // 0=Uniform, 1=UniformToFill, 2=Fill
    private int _loopMode;   // 0=Playlist, 1=Single, 2=Stop

    private TimeSpan? _abPointA;
    private TimeSpan? _abPointB;
    private List<SubtitleCue> _subtitles = new();
    private readonly CancellationTokenSource _ffmpegCts = new();

    public event Action<string>? TitleChanged;

    public MediaPlayerView(string filePath)
    {
        InitializeComponent();
        _playlist = BuildSiblingMediaList(filePath);
        _currentIndex = Math.Max(0, _playlist.FindIndex(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase)));

        PlaylistBox.ItemsSource = _playlist.Select(Path.GetFileName).ToList();
        PlaylistCountText.Text = $"{_playlist.Count} 项";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += OnTimerTick;

        _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); OsdBanner.Visibility = Visibility.Collapsed; };

        _idleHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _idleHideTimer.Tick += (_, _) =>
        {
            _idleHideTimer.Stop();
            if (_isFullscreen && _isPlaying && !ControlDock.IsMouseOver)
            {
                ControlDock.Visibility = Visibility.Collapsed;
                StageGrid.Cursor = System.Windows.Input.Cursors.None;
            }
        };

        // Distinguish single-click (play/pause) vs double-click (toggle true fullscreen)
        _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            TogglePlayPause();
        };

        Loaded += (_, _) => Focus();
        LoadCurrentMedia();
    }

    private static List<string> BuildSiblingMediaList(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var list = Directory.EnumerateFiles(dir)
                    .Where(FileClassifier.IsMedia)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (list.Count > 0) return list;
            }
        }
        catch { }
        return new List<string> { filePath };
    }

    private void ShowOsd(string message)
    {
        OsdText.Text = message;
        OsdBanner.Visibility = Visibility.Visible;
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    private void LoadCurrentMedia()
    {
        if (_playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        string name = Path.GetFileName(path);

        _abPointA = null;
        _abPointB = null;
        AbLoopBtn.Content = "A-B";
        _subtitles.Clear();
        SubtitleBorder.Visibility = Visibility.Collapsed;
        TryAutoLoadSubtitle(path);

        ErrorText.Visibility = Visibility.Collapsed;
        bool isAudio = FileClassifier.IsAudio(path);
        AudioOverlay.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        AudioTitleText.Text = name;
        FileInfoText.Text = $"{name} ({_currentIndex + 1}/{_playlist.Count})";
        PlaylistBox.SelectedIndex = _currentIndex;
        TitleChanged?.Invoke(name);

        try
        {
            Player.Stop();
            Player.Source = new Uri(path);
            Player.Volume = VolumeSlider.Value;
            Player.SpeedRatio = _speeds[_speedIndex];
            Player.Play();
            _isPlaying = true;
            PlayPauseBtn.Content = "⏸";
            _timer.Start();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"无法播放媒体：{ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void TryAutoLoadSubtitle(string mediaPath)
    {
        string baseNoExt = Path.Combine(Path.GetDirectoryName(mediaPath) ?? "", Path.GetFileNameWithoutExtension(mediaPath));
        foreach (string ext in new[] { ".srt", ".vtt" })
        {
            string subPath = baseNoExt + ext;
            if (File.Exists(subPath))
            {
                LoadSubtitleFile(subPath, silent: true);
                break;
            }
        }
    }

    private void LoadSubtitleFile(string subPath, bool silent = false)
    {
        try
        {
            string raw = File.ReadAllText(subPath, Encoding.UTF8);
            var cues = new List<SubtitleCue>();
            var blocks = Regex.Split(raw.Replace("\r\n", "\n"), @"\n{2,}");
            var timeRe = new Regex(@"(\d{1,2}:\d{2}:\d{2}[,\.]\d{3})\s*-->\s*(\d{1,2}:\d{2}:\d{2}[,\.]\d{3})");

            foreach (string block in blocks)
            {
                var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                int timeIdx = Array.FindIndex(lines, l => timeRe.IsMatch(l));
                if (timeIdx < 0) continue;
                var m = timeRe.Match(lines[timeIdx]);
                if (TryParseSubTime(m.Groups[1].Value, out var s) && TryParseSubTime(m.Groups[2].Value, out var e))
                {
                    string txt = string.Join("\n", lines.Skip(timeIdx + 1));
                    txt = Regex.Replace(txt, "<[^>]+>", "").Trim();
                    if (!string.IsNullOrEmpty(txt))
                        cues.Add(new SubtitleCue(s, e, txt));
                }
            }
            _subtitles = cues;
            if (!silent) ShowOsd($"💬 已加载字幕（{cues.Count} 条）");
        }
        catch (Exception ex)
        {
            if (!silent) ShowOsd($"字幕加载失败：{ex.Message}");
        }
    }

    private static bool TryParseSubTime(string s, out TimeSpan ts) =>
        TimeSpan.TryParse(s.Replace(',', '.'), out ts);

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
        {
            var total = Player.NaturalDuration.TimeSpan;
            _totalDurationSec = Math.Max(0.001, total.TotalSeconds);
            TotalTimeText.Text = FormatTime(total);
            UpdateSeekBarVisual(0);
        }
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        if (_loopMode == 1)
        {
            Player.Position = TimeSpan.Zero;
            Player.Play();
        }
        else if (_loopMode == 0 && _playlist.Count > 1)
        {
            StepMedia(1);
        }
        else
        {
            _isPlaying = false;
            PlayPauseBtn.Content = "▶";
            Player.Position = TimeSpan.Zero;
            Player.Stop();
        }
    }

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        ErrorText.Text = $"解码失败（系统可能缺少对应编解码器）：\n{e.ErrorException?.Message}";
        ErrorText.Visibility = Visibility.Visible;
        _timer.Stop();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!Player.NaturalDuration.HasTimeSpan) return;
        var pos = Player.Position;

        // A-B Loop check
        if (_abPointA.HasValue && _abPointB.HasValue && pos >= _abPointB.Value)
        {
            Player.Position = _abPointA.Value;
            pos = _abPointA.Value;
        }

        if (!_isSeeking && Environment.TickCount64 >= _ignoreTimerUntilMs)
        {
            _currentSeekSec = pos.TotalSeconds;
            UpdateSeekBarVisual(_currentSeekSec);
            CurrentTimeText.Text = FormatTime(pos);
        }

        // Subtitle sync
        if (_subtitles.Count > 0)
        {
            var cue = _subtitles.FirstOrDefault(c => pos >= c.Start && pos <= c.End);
            if (cue != null)
            {
                SubtitleText.Text = cue.Text;
                SubtitleBorder.Visibility = Visibility.Visible;
            }
            else
            {
                SubtitleBorder.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void TogglePlayPause()
    {
        if (_isPlaying)
        {
            Player.Pause();
            _isPlaying = false;
            PlayPauseBtn.Content = "▶";
            ShowOsd("⏸ 已暂停");
        }
        else
        {
            Player.Play();
            _isPlaying = true;
            PlayPauseBtn.Content = "⏸";
            ShowOsd("▶ 继续播放");
        }
    }

    private void ToggleFullscreen()
    {
        _isFullscreen = !_isFullscreen;
        if (Window.GetWindow(this) is MainWindow mainWin)
            mainWin.SetTrueFullscreen(_isFullscreen);

        FullscreenBtn.Content = _isFullscreen ? "⤢" : "⛶";
        if (_isFullscreen)
        {
            PlaylistDrawer.Visibility = Visibility.Collapsed;
            ShowOsd("⛶ 已进入全屏（双击或按 Esc 退出）");
            _idleHideTimer.Stop();
            _idleHideTimer.Start();
        }
        else
        {
            _idleHideTimer.Stop();
            ControlDock.Visibility = Visibility.Visible;
            StageGrid.Cursor = System.Windows.Input.Cursors.Arrow;
            ShowOsd("已退出全屏");
        }
    }

    private void StepMedia(int delta)
    {
        if (_playlist.Count <= 1) return;
        _currentIndex = (_currentIndex + delta + _playlist.Count) % _playlist.Count;
        LoadCurrentMedia();
    }

    private void SeekRelative(double seconds)
    {
        if (!Player.NaturalDuration.HasTimeSpan) return;
        var next = Math.Clamp(Player.Position.TotalSeconds + seconds, 0, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Position = TimeSpan.FromSeconds(next);
        _currentSeekSec = next;
        _ignoreTimerUntilMs = Environment.TickCount64 + 160;
        UpdateSeekBarVisual(next);
        CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(next));
        ShowOsd(seconds > 0 ? $"⏩ +{seconds:0}s ({CurrentTimeText.Text})" : $"⏪ {seconds:0}s ({CurrentTimeText.Text})");
    }

    private void AdjustVolume(double delta)
    {
        double v = Math.Clamp(VolumeSlider.Value + delta, 0, 1);
        VolumeSlider.Value = v;
        Player.Volume = v;
        if (_isMuted && v > 0) { _isMuted = false; Player.IsMuted = false; MuteBtn.Content = "🔊"; }
        ShowOsd($"🔊 音量 {Math.Round(v * 100)}%");
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        if (e.ClickCount >= 2)
        {
            _clickTimer.Stop();
            ToggleFullscreen();
        }
        else
        {
            _clickTimer.Stop();
            _clickTimer.Start();
        }
    }

    private void OnStageMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isFullscreen) return;
        ControlDock.Visibility = Visibility.Visible;
        StageGrid.Cursor = System.Windows.Input.Cursors.Arrow;
        _idleHideTimer.Stop();
        _idleHideTimer.Start();
    }

    private void OnStageMouseWheel(object sender, MouseWheelEventArgs e)
    {
        AdjustVolume(e.Delta > 0 ? 0.05 : -0.05);
        e.Handled = true;
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => TogglePlayPause();
    private void OnPrevClick(object sender, RoutedEventArgs e) => StepMedia(-1);
    private void OnNextClick(object sender, RoutedEventArgs e) => StepMedia(1);
    private void OnRewindClick(object sender, RoutedEventArgs e) => SeekRelative(-5);
    private void OnForwardClick(object sender, RoutedEventArgs e) => SeekRelative(5);
    private void OnToggleFullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void OnStepFrameClick(object sender, RoutedEventArgs e)
    {
        if (!Player.NaturalDuration.HasTimeSpan) return;
        Player.Pause();
        _isPlaying = false;
        PlayPauseBtn.Content = "▶";
        var next = Player.Position + TimeSpan.FromMilliseconds(42); // ~1 frame at 24fps
        if (next < Player.NaturalDuration.TimeSpan)
            Player.Position = next;
        ShowOsd($"⏭ 单帧步进 ({FormatTime(Player.Position)})");
    }

    private void OnAbLoopClick(object sender, RoutedEventArgs e)
    {
        if (!_abPointA.HasValue)
        {
            _abPointA = Player.Position;
            AbLoopBtn.Content = "A→?";
            ShowOsd($"🔁 已设起点 A: {FormatTime(_abPointA.Value)}");
        }
        else if (!_abPointB.HasValue)
        {
            if (Player.Position > _abPointA.Value)
            {
                _abPointB = Player.Position;
                AbLoopBtn.Content = "A⇄B";
                AbExportBtn.Visibility = Visibility.Visible;
                ShowOsd($"🔁 A-B 循环：{FormatTime(_abPointA.Value)} → {FormatTime(_abPointB.Value)}");
            }
        }
        else
        {
            _abPointA = null;
            _abPointB = null;
            AbLoopBtn.Content = "A-B";
            AbExportBtn.Visibility = Visibility.Collapsed;
            ShowOsd("已取消 A-B 循环");
        }
    }

    private async void OnExportAbClipClick(object sender, RoutedEventArgs e)
    {
        if (!_abPointA.HasValue || !_abPointB.HasValue || _playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        string outDir = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory;
        ShowOsd("✂️ 正在零重编码无损导出 A-B 片段...");
        try
        {
            string outFile = await MediaConverterService.LosslessCutMediaAsync(path, _abPointA.Value, _abPointB.Value, outDir, _ffmpegCts.Token);
            ShowOsd($"✅ 已无损导出：{Path.GetFileName(outFile)}");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "顺压无损剪辑", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnMuteExportClick(object sender, RoutedEventArgs e)
    {
        if (_playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        ShowOsd("🔇 正在 1 秒无损去音轨导出...");
        try
        {
            string outFile = await MediaConverterService.LosslessMuteOrRotateAsync(path, Path.GetDirectoryName(path) ?? Environment.CurrentDirectory, mute: true, ct: _ffmpegCts.Token);
            ShowOsd($"✅ 已导出静音版：{Path.GetFileName(outFile)}");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "顺压播放器", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void OnRotateExportClick(object sender, RoutedEventArgs e)
    {
        if (_playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        ShowOsd("🔄 正在无损旋转 90° 导出...");
        try
        {
            string outFile = await MediaConverterService.LosslessMuteOrRotateAsync(path, Path.GetDirectoryName(path) ?? Environment.CurrentDirectory, mute: false, rotateDegrees: 90, ct: _ffmpegCts.Token);
            ShowOsd($"✅ 已导出旋转版：{Path.GetFileName(outFile)}");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "顺压播放器", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnLoadSubtitleClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择外挂字幕文件",
            Filter = "字幕文件 (*.srt;*.vtt)|*.srt;*.vtt|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
            LoadSubtitleFile(dlg.FileName);
    }

    private void OnAspectCycleClick(object sender, RoutedEventArgs e)
    {
        _aspectMode = (_aspectMode + 1) % 3;
        (Player.Stretch, AspectBtn.Content) = _aspectMode switch
        {
            1 => (Stretch.UniformToFill, "📐 铺满"),
            2 => (Stretch.Fill, "📐 拉伸"),
            _ => (Stretch.Uniform, "📐 适应")
        };
        ShowOsd($"画面比例：{AspectBtn.Content}");
    }

    private void OnLoopModeCycleClick(object sender, RoutedEventArgs e)
    {
        _loopMode = (_loopMode + 1) % 3;
        LoopModeBtn.Content = _loopMode switch
        {
            1 => "🔂 单曲",
            2 => "⏹ 播完停",
            _ => "🔁 列表"
        };
        ShowOsd($"播放模式：{LoopModeBtn.Content}");
    }

    private void OnTogglePlaylistClick(object sender, RoutedEventArgs e)
    {
        PlaylistDrawer.Visibility = PlaylistDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPlaylistDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistBox.SelectedIndex >= 0 && PlaylistBox.SelectedIndex < _playlist.Count)
        {
            _currentIndex = PlaylistBox.SelectedIndex;
            LoadCurrentMedia();
        }
    }

    private void OnSpeedCycleClick(object sender, RoutedEventArgs e) => SetSpeedIndex((_speedIndex + 1) % _speeds.Length);

    private void SetSpeedIndex(int idx)
    {
        _speedIndex = Math.Clamp(idx, 0, _speeds.Length - 1);
        double spd = _speeds[_speedIndex];
        Player.SpeedRatio = spd;
        SpeedBtn.Content = $"{spd:0.##}x";
        ShowOsd($"⚡ 倍速：{spd:0.##}x");
    }

    private void OnSnapshotClick(object sender, RoutedEventArgs e)
    {
        if (Player.ActualWidth <= 0 || Player.ActualHeight <= 0 || _playlist.Count == 0) return;
        try
        {
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)Math.Max(1, Player.ActualWidth),
                (int)Math.Max(1, Player.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            rtb.Render(Player);

            string srcPath = _playlist[_currentIndex];
            string dir = Path.GetDirectoryName(srcPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string fileName = $"{Path.GetFileNameWithoutExtension(srcPath)}_frame_{DateTime.Now:HHmmss}.png";
            string outPath = Path.Combine(dir, fileName);

            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(outPath);
            enc.Save(fs);
            ShowOsd($"📸 已保存截图：{fileName}");
        }
        catch (Exception ex) { ShowOsd($"截图失败：{ex.Message}"); }
    }

    private void OnMediaInfoClick(object sender, RoutedEventArgs e)
    {
        if (_playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        var fi = new FileInfo(path);
        string dur = Player.NaturalDuration.HasTimeSpan ? FormatTime(Player.NaturalDuration.TimeSpan) : "未知";
        double bitrateKbps = Player.NaturalDuration.HasTimeSpan && Player.NaturalDuration.TimeSpan.TotalSeconds > 0
            ? (fi.Length * 8.0 / 1000.0) / Player.NaturalDuration.TimeSpan.TotalSeconds
            : 0;

        string info =
            $"文件名：{fi.Name}\n" +
            $"文件大小：{FlowZip.Models.FileEntryItem.FormatBytes(fi.Length)}\n" +
            $"视频分辨率：{Player.NaturalVideoWidth} × {Player.NaturalVideoHeight}\n" +
            $"总时长：{dur}\n" +
            $"平均码率：{(bitrateKbps > 0 ? $"{bitrateKbps:F0} kbps" : "未知")}\n" +
            $"包含视频轨：{(Player.HasVideo ? "是" : "否")}\n" +
            $"包含音频轨：{(Player.HasAudio ? "是" : "否")}";
        System.Windows.MessageBox.Show(info, "媒体编码信息透视", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        _isMuted = !_isMuted;
        Player.IsMuted = _isMuted;
        MuteBtn.Content = _isMuted ? "🔇" : "🔊";
        ShowOsd(_isMuted ? "🔇 已静音" : "🔊 取消静音");
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Player != null) Player.Volume = e.NewValue;
    }

    private void UpdateSeekBarVisual(double seconds)
    {
        double w = SeekBarHost.ActualWidth;
        if (w <= 0 || _totalDurationSec <= 0) return;
        double ratio = Math.Clamp(seconds / _totalDurationSec, 0.0, 1.0);
        double px = ratio * w;
        SeekPlayedFill.Width = px;
        SeekThumbTransform.X = px - (SeekThumb.Width / 2.0);

        // Render A-B loop highlight segment directly on seek bar
        if (_abPointA.HasValue && _abPointB.HasValue)
        {
            double ax = Math.Clamp(_abPointA.Value.TotalSeconds / _totalDurationSec, 0, 1) * w;
            double bx = Math.Clamp(_abPointB.Value.TotalSeconds / _totalDurationSec, 0, 1) * w;
            AbRangeTransform.X = ax;
            AbRangeFill.Width = Math.Max(3, bx - ax);
            AbRangeFill.Visibility = Visibility.Visible;
        }
        else
        {
            AbRangeFill.Visibility = Visibility.Collapsed;
        }
    }

    private double PointToSeconds(double x)
    {
        double w = Math.Max(1.0, SeekBarHost.ActualWidth);
        double ratio = Math.Clamp(x / w, 0.0, 1.0);
        return ratio * _totalDurationSec;
    }

    private void OnSeekBarSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSeekBarVisual(_currentSeekSec);

    private void OnSeekBarMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        SeekTrackBg.Height = 7;
        SeekHoverFill.Height = 7;
        SeekPlayedFill.Height = 7;
        SeekThumb.Width = 16;
        SeekThumb.Height = 16;
        UpdateSeekBarVisual(_currentSeekSec);
    }

    private void OnSeekBarMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isSeeking)
        {
            SeekTrackBg.Height = 5;
            SeekHoverFill.Height = 5;
            SeekPlayedFill.Height = 5;
            SeekThumb.Width = 14;
            SeekThumb.Height = 14;
            SeekHoverFill.Width = 0;
            SeekHoverTip.Visibility = Visibility.Collapsed;
            UpdateSeekBarVisual(_currentSeekSec);
        }
    }

    private void OnSeekBarMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_totalDurationSec <= 0) return;
        _isSeeking = true;
        SeekBarHost.CaptureMouse();

        double sec = PointToSeconds(e.GetPosition(SeekBarHost).X);
        _currentSeekSec = sec;
        UpdateSeekBarVisual(sec);
        CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(sec));
        Player.Position = TimeSpan.FromSeconds(sec);
        _lastScrubApplyMs = Environment.TickCount64;
        e.Handled = true;
    }

    private void OnSeekBarMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_totalDurationSec <= 0) return;
        double x = Math.Clamp(e.GetPosition(SeekBarHost).X, 0, SeekBarHost.ActualWidth);
        double sec = PointToSeconds(x);

        // Update floating hover timestamp pill
        SeekHoverFill.Width = x;
        SeekHoverTipText.Text = FormatTime(TimeSpan.FromSeconds(sec));
        SeekHoverTip.Visibility = Visibility.Visible;
        double tipX = Math.Clamp(x - 24, 0, Math.Max(0, SeekBarHost.ActualWidth - 54));
        SeekHoverTipTransform.X = tipX;

        if (!_isSeeking) return;

        // 60fps instant visual scrub + 75ms throttled live decoder seek for buttery-smooth frame preview
        _currentSeekSec = sec;
        UpdateSeekBarVisual(sec);
        CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(sec));

        long now = Environment.TickCount64;
        if (now - _lastScrubApplyMs >= 75)
        {
            _lastScrubApplyMs = now;
            Player.Position = TimeSpan.FromSeconds(sec);
        }
    }

    private void OnSeekBarMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSeeking) return;
        _isSeeking = false;
        SeekBarHost.ReleaseMouseCapture();

        double sec = PointToSeconds(e.GetPosition(SeekBarHost).X);
        _currentSeekSec = sec;
        _ignoreTimerUntilMs = Environment.TickCount64 + 180;
        UpdateSeekBarVisual(sec);
        CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(sec));
        Player.Position = TimeSpan.FromSeconds(sec);

        if (!SeekBarHost.IsMouseOver)
            OnSeekBarMouseLeave(sender, e);
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Space: TogglePlayPause(); e.Handled = true; break;
            case Key.Enter or Key.F11: ToggleFullscreen(); e.Handled = true; break;
            case Key.Escape when _isFullscreen: ToggleFullscreen(); e.Handled = true; break;
            case Key.Left: SeekRelative(shift ? -30 : -5); e.Handled = true; break;
            case Key.Right: SeekRelative(shift ? 30 : 5); e.Handled = true; break;
            case Key.Up: AdjustVolume(0.05); e.Handled = true; break;
            case Key.Down: AdjustVolume(-0.05); e.Handled = true; break;
            case Key.M: OnMuteClick(sender, e); e.Handled = true; break;
            case Key.OemOpenBrackets: SetSpeedIndex(_speedIndex - 1); e.Handled = true; break;
            case Key.OemCloseBrackets: SetSpeedIndex(_speedIndex + 1); e.Handled = true; break;
            case Key.OemPeriod: OnStepFrameClick(sender, e); e.Handled = true; break;
            case Key.S: OnSnapshotClick(sender, e); e.Handled = true; break;
            case Key.R: OnViewRotateClick(sender, e); e.Handled = true; break;
            case Key.L: OnTogglePlaylistClick(sender, e); e.Handled = true; break;
        }
    }

    private int _viewRotationAngle;

    private void OnViewRotateClick(object sender, RoutedEventArgs e)
    {
        _viewRotationAngle = (_viewRotationAngle + 90) % 360;
        Player.LayoutTransform = _viewRotationAngle == 0
            ? System.Windows.Media.Transform.Identity
            : new System.Windows.Media.RotateTransform(_viewRotationAngle);
        ViewRotateBtn.Content = $"↻ {_viewRotationAngle}°";
        ShowOsd($"↻ 播放画面旋转：{_viewRotationAngle}°");
    }

    private static string FormatTime(TimeSpan ts) =>
        ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");

    public void Dispose()
    {
        try { _ffmpegCts.Cancel(); _ffmpegCts.Dispose(); } catch { }
        if (_isFullscreen && Window.GetWindow(this) is MainWindow mainWin)
            mainWin.SetTrueFullscreen(false);
        _timer.Stop();
        _osdTimer.Stop();
        _idleHideTimer.Stop();
        _clickTimer.Stop();
        Player.Stop();
        Player.Source = null;
    }
}
