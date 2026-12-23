using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FlowZip.Services;

namespace FlowZip.Views;

public partial class MediaPlayerView : UserControl, IDisposable
{
    private readonly List<string> _playlist;
    private int _currentIndex;
    private readonly DispatcherTimer _timer;
    private bool _isPlaying;
    private bool _isSeeking;
    private bool _isMuted;
    private readonly double[] _speeds = { 0.5, 1.0, 1.25, 1.5, 2.0 };
    private int _speedIndex = 1;

    public event Action<string>? TitleChanged;

    public MediaPlayerView(string filePath)
    {
        InitializeComponent();
        _playlist = BuildSiblingMediaList(filePath);
        _currentIndex = Math.Max(0, _playlist.FindIndex(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase)));

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += OnTimerTick;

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

    private void LoadCurrentMedia()
    {
        if (_playlist.Count == 0) return;
        string path = _playlist[_currentIndex];
        string name = Path.GetFileName(path);

        ErrorText.Visibility = Visibility.Collapsed;
        bool isAudio = FileClassifier.IsAudio(path);
        AudioOverlay.Visibility = isAudio ? Visibility.Visible : Visibility.Collapsed;
        AudioTitleText.Text = name;
        FileInfoText.Text = $"{name}  ({_currentIndex + 1}/{_playlist.Count})";
        TitleChanged?.Invoke(name);

        try
        {
            Player.Stop();
            Player.Source = new Uri(path);
            Player.Volume = VolumeSlider.Value;
            Player.SpeedRatio = _speeds[_speedIndex];
            Player.Play();
            _isPlaying = true;
            PlayPauseBtn.Content = "⏸ 暂停";
            _timer.Start();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"无法播放媒体：{ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
        {
            var total = Player.NaturalDuration.TimeSpan;
            SeekSlider.Maximum = total.TotalSeconds;
            TotalTimeText.Text = FormatTime(total);
        }
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        if (_playlist.Count > 1)
        {
            StepMedia(1);
        }
        else
        {
            _isPlaying = false;
            PlayPauseBtn.Content = "▶ 播放";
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
        if (_isSeeking || !Player.NaturalDuration.HasTimeSpan) return;
        SeekSlider.Value = Player.Position.TotalSeconds;
        CurrentTimeText.Text = FormatTime(Player.Position);
    }

    private void TogglePlayPause()
    {
        if (_isPlaying)
        {
            Player.Pause();
            _isPlaying = false;
            PlayPauseBtn.Content = "▶ 播放";
        }
        else
        {
            Player.Play();
            _isPlaying = true;
            PlayPauseBtn.Content = "⏸ 暂停";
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
        SeekSlider.Value = next;
        CurrentTimeText.Text = FormatTime(Player.Position);
    }

    private void OnSurfaceClick(object sender, MouseButtonEventArgs e)
    {
        Focus();
        TogglePlayPause();
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => TogglePlayPause();
    private void OnPrevClick(object sender, RoutedEventArgs e) => StepMedia(-1);
    private void OnNextClick(object sender, RoutedEventArgs e) => StepMedia(1);
    private void OnRewindClick(object sender, RoutedEventArgs e) => SeekRelative(-5);
    private void OnForwardClick(object sender, RoutedEventArgs e) => SeekRelative(5);

    private void OnSpeedCycleClick(object sender, RoutedEventArgs e)
    {
        _speedIndex = (_speedIndex + 1) % _speeds.Length;
        double spd = _speeds[_speedIndex];
        Player.SpeedRatio = spd;
        SpeedBtn.Content = $"{spd:0.##}x";
    }

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        _isMuted = !_isMuted;
        Player.IsMuted = _isMuted;
        MuteBtn.Content = _isMuted ? "🔇" : "🔊";
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Player != null)
            Player.Volume = e.NewValue;
    }

    private void OnSeekMouseDown(object sender, MouseButtonEventArgs e) => _isSeeking = true;

    private void OnSeekMouseUp(object sender, MouseButtonEventArgs e)
    {
        _isSeeking = false;
        Player.Position = TimeSpan.FromSeconds(SeekSlider.Value);
    }

    private void OnSeekValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSeeking)
            CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(e.NewValue));
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space:
                TogglePlayPause();
                e.Handled = true;
                break;
            case Key.Left:
                SeekRelative(-5);
                e.Handled = true;
                break;
            case Key.Right:
                SeekRelative(5);
                e.Handled = true;
                break;
        }
    }

    private static string FormatTime(TimeSpan ts) =>
        ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");

    public void Dispose()
    {
        _timer.Stop();
        Player.Stop();
        Player.Source = null;
    }
}
