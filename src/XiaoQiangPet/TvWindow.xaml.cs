using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class TvWindow : Window
{
    private IReadOnlyList<TvProgram> _programs = [];
    private int _index;
    private bool _closingForExit;
    private bool _isMuted;
    private bool _isPlaying;
    private readonly DispatcherTimer _videoTrackCheckTimer;

    public TvWindow(string petName)
    {
        InitializeComponent();
        Title = $"{petName}的小电视";
        FolderButton.ToolTip = TvProgramLibrary.ProgramsDirectory;
        OpenFileButton.IsEnabled = false;
        _videoTrackCheckTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _videoTrackCheckTimer.Tick += (_, _) => CheckOpenedVideoTrack();
        Loaded += (_, _) =>
        {
            ReloadPlaylist();
            if (_programs.Count > 0) PlayCurrent(autoStart: true);
            else ShowEmptyState();
        };
    }

    public void BringForward()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void CloseForExit()
    {
        _closingForExit = true;
        StopPlayback();
        Close();
    }

    public void NextProgram()
    {
        if (_programs.Count == 0)
        {
            ReloadPlaylist();
            if (_programs.Count == 0)
            {
                ShowEmptyState();
                return;
            }
        }

        _index = (_index + 1) % _programs.Count;
        PlayCurrent(autoStart: true);
    }

    public void PreviousProgram()
    {
        if (_programs.Count == 0) return;
        _index = (_index - 1 + _programs.Count) % _programs.Count;
        PlayCurrent(autoStart: true);
    }

    private void ReloadPlaylist()
    {
        _programs = TvProgramLibrary.LoadPrograms();
        if (_programs.Count == 0)
        {
            _index = 0;
            return;
        }

        _index = Math.Clamp(_index, 0, _programs.Count - 1);
    }

    private void PlayCurrent(bool autoStart)
    {
        if (_programs.Count == 0)
        {
            ShowEmptyState();
            return;
        }

        var program = _programs[_index];
        EmptyHint.Visibility = Visibility.Collapsed;
        VideoStatusPanel.Visibility = Visibility.Collapsed;
        VideoStatusText.Text = string.Empty;
        ScreenPlayer.Visibility = Visibility.Visible;
        OpenFileButton.IsEnabled = File.Exists(program.FilePath);
        ProgramTitle.Text = program.Title;
        ProgramMeta.Text = program.Year is int year
            ? $"{year} · {_index + 1}/{_programs.Count}"
            : $"本地节目 · {_index + 1}/{_programs.Count}";
        ChannelBadge.Text = $"CH {_index + 1}";

        try
        {
            ScreenPlayer.Stop();
            ScreenPlayer.Close();
            // MediaElement needs a file:// URI; Absolute path Uri works for local files.
            ScreenPlayer.Source = new Uri(program.FilePath, UriKind.Absolute);
            ScreenPlayer.Position = TimeSpan.Zero;
            ScreenPlayer.IsMuted = _isMuted;
            ScreenPlayer.Volume = 1.0;
            if (autoStart)
            {
                ScreenPlayer.Play();
                _isPlaying = true;
                PlayPauseButton.Content = "Ⅱ";
            }
            else
            {
                _isPlaying = false;
                PlayPauseButton.Content = "▶";
            }
        }
        catch (Exception ex)
        {
            ProgramMeta.Text = $"打不开：{ex.Message}";
            ShowVideoStatus("这个节目打不开。可以点「外播」用系统播放器试一下。");
            _isPlaying = false;
            PlayPauseButton.Content = "▶";
        }
    }

    private void ShowEmptyState()
    {
        StopPlayback();
        ScreenPlayer.Visibility = Visibility.Collapsed;
        EmptyHint.Visibility = Visibility.Visible;
        ProgramTitle.Text = "没有可播节目";
        ProgramMeta.Text = $"点「节目夹」打开：\n{TvProgramLibrary.ProgramsDirectory}";
        ChannelBadge.Text = "--";
        OpenFileButton.IsEnabled = false;
        _isPlaying = false;
        PlayPauseButton.Content = "▶";
    }

    private void StopPlayback()
    {
        try
        {
            _videoTrackCheckTimer.Stop();
            ScreenPlayer.Stop();
            ScreenPlayer.Close();
            ScreenPlayer.Source = null;
            _isPlaying = false;
        }
        catch
        {
            // Ignore shutdown race.
        }
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => PreviousProgram();

    private void Next_Click(object sender, RoutedEventArgs e) => NextProgram();

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_programs.Count == 0)
        {
            ReloadPlaylist();
            if (_programs.Count == 0)
            {
                ShowEmptyState();
                return;
            }

            PlayCurrent(autoStart: true);
            return;
        }

        if (ScreenPlayer.Source is null)
        {
            PlayCurrent(autoStart: true);
            return;
        }

        if (PlayPauseButton.Content as string == "Ⅱ")
        {
            ScreenPlayer.Pause();
            _videoTrackCheckTimer.Stop();
            _isPlaying = false;
            PlayPauseButton.Content = "▶";
        }
        else
        {
            VideoStatusPanel.Visibility = Visibility.Collapsed;
            ScreenPlayer.Play();
            _isPlaying = true;
            StartVideoTrackCheck();
            PlayPauseButton.Content = "Ⅱ";
        }
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _isMuted = !_isMuted;
        ScreenPlayer.IsMuted = _isMuted;
        MuteButton.Content = _isMuted ? "静" : "音";
        MuteButton.Background = _isMuted
            ? new SolidColorBrush(Color.FromRgb(0x6B, 0x4E, 0x3A))
            : new SolidColorBrush(Color.FromRgb(0x3A, 0x38, 0x34));
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (_programs.Count == 0) return;
        var program = _programs[_index];
        if (!File.Exists(program.FilePath)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = program.FilePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ProgramMeta.Text = $"外播失败：{ex.Message}";
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        TvProgramLibrary.EnsureLibraryReady();
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{TvProgramLibrary.ProgramsDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ProgramMeta.Text = $"打不开节目夹：{ex.Message}";
        }

        ReloadPlaylist();
        if (_programs.Count > 0 && ScreenPlayer.Source is null) PlayCurrent(autoStart: false);
        else if (_programs.Count == 0) ShowEmptyState();
        else ProgramMeta.Text = $"已刷新 · {_programs.Count} 个节目";
    }

    private void ScreenPlayer_MediaOpened(object sender, RoutedEventArgs e)
    {
        EmptyHint.Visibility = Visibility.Collapsed;
        ScreenPlayer.Visibility = Visibility.Visible;
        var videoWidth = ScreenPlayer.NaturalVideoWidth;
        var videoHeight = ScreenPlayer.NaturalVideoHeight;
        var duration = ScreenPlayer.NaturalDuration.HasTimeSpan
            ? FormatDuration(ScreenPlayer.NaturalDuration.TimeSpan)
            : "未知时长";
        ProgramMeta.Text = videoWidth > 0 && videoHeight > 0
            ? $"视频 {videoWidth}×{videoHeight} · {duration} · {_index + 1}/{_programs.Count}"
            : $"已打开 · {duration} · {_index + 1}/{_programs.Count}";

        if (_isPlaying) StartVideoTrackCheck();
        else if (videoWidth <= 0 || videoHeight <= 0) ShowHevcOrMissingVideoHint();
    }

    private void ScreenPlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        _videoTrackCheckTimer.Stop();
        _isPlaying = false;
        if (_programs.Count <= 1)
        {
            ScreenPlayer.Position = TimeSpan.Zero;
            ScreenPlayer.Play();
            _isPlaying = true;
            StartVideoTrackCheck();
            return;
        }

        NextProgram();
    }

    private void ScreenPlayer_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        ProgramMeta.Text = $"播放失败：{e.ErrorException?.Message ?? "未知错误"}";
        ShowVideoStatus("播放失败。\n可点「外播」用系统播放器打开；HEVC 节目也可转成 H.264 MP4。");
        _isPlaying = false;
        PlayPauseButton.Content = "▶";
    }

    private void StartVideoTrackCheck()
    {
        _videoTrackCheckTimer.Stop();
        _videoTrackCheckTimer.Start();
    }

    private void CheckOpenedVideoTrack()
    {
        _videoTrackCheckTimer.Stop();
        if (!_isPlaying || ScreenPlayer.Source is null) return;
        if (ScreenPlayer.NaturalVideoWidth <= 0 || ScreenPlayer.NaturalVideoHeight <= 0)
        {
            ShowHevcOrMissingVideoHint();
        }
    }

    private void ShowHevcOrMissingVideoHint()
    {
        var path = _programs.Count > 0 ? _programs[_index].FilePath : null;
        var hevc = path is not null && LooksLikeHevc(path);
        ShowVideoStatus(hevc
            ? "这个文件是 HEVC（H.265），小电视内置播放器解不出画面。\n请点「外播」，或转成 H.264 的 MP4 后再放进节目夹。"
            : "听得到声音但没有画面。\n可点「外播」测试系统播放器，或换 H.264 MP4。");
    }

    private static bool LooksLikeHevc(string path)
    {
        try
        {
            var length = (int)Math.Min(new FileInfo(path).Length, 1_500_000);
            if (length <= 0) return false;
            var buffer = new byte[length];
            using var stream = File.OpenRead(path);
            var read = stream.Read(buffer, 0, buffer.Length);
            var text = Encoding.ASCII.GetString(buffer, 0, read);
            return text.Contains("hvc1", StringComparison.Ordinal) ||
                   text.Contains("hev1", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private void ShowVideoStatus(string message)
    {
        VideoStatusText.Text = message;
        VideoStatusPanel.Visibility = Visibility.Visible;
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss")
            : duration.ToString(@"m\:ss");
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closingForExit)
        {
            StopPlayback();
            return;
        }

        StopPlayback();
        e.Cancel = true;
        Hide();
    }
}
