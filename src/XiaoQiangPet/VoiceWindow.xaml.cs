using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public sealed record VoiceTurnResult(string Reply, bool CommandExecuted);

public partial class VoiceWindow : Window
{
    private readonly VoiceService _voice = new();
    private readonly AliyunNlsSpeechService _aliyunSpeech = new();
    private readonly CredentialService _credentials;
    private readonly Func<AppSettings> _settings;
    private readonly Func<string, CancellationToken, Task<VoiceTurnResult>> _handleTextAsync;
    private readonly Func<bool> _speakEnabled;
    private readonly Func<IReadOnlyList<string>> _commandPhrases;
    private CancellationTokenSource? _turnCancellation;
    private CancellationTokenSource? _recordStop;
    private bool _isRecording;
    private bool _closingForExit;

    public VoiceWindow(
        string petName,
        Func<string, CancellationToken, Task<VoiceTurnResult>> handleTextAsync,
        Func<bool> speakEnabled,
        CredentialService credentials,
        Func<AppSettings> settings,
        Func<IReadOnlyList<string>>? commandPhrases = null)
    {
        InitializeComponent();
        _handleTextAsync = handleTextAsync;
        _speakEnabled = speakEnabled;
        _credentials = credentials;
        _settings = settings;
        _commandPhrases = commandPhrases ?? (() => Array.Empty<string>());
        TitleText.Text = $"和{petName}语音说话";
        Loaded += (_, _) => CheckVoiceAvailability();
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
        Close();
    }

    private async void Listen_Click(object sender, RoutedEventArgs e)
    {
        // During Aliyun recording, this button means "I'm done speaking" — not abort.
        if (_isRecording && _recordStop is not null)
        {
            try { _recordStop.Cancel(); } catch { }
            StatusText.Text = "正在上传阿里云识别……";
            ListenButton.Content = "处理中";
            ListenButton.IsEnabled = false;
            return;
        }

        if (_turnCancellation is not null)
        {
            CancelTurn();
            return;
        }

        var useAliyun = ShouldUseAliyunSpeech(out var missingReason);
        _turnCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(useAliyun ? 90 : 45));
        var cancellation = _turnCancellation;
        ListenButton.Content = useAliyun ? "说完了" : "停止";
        ManualSendButton.IsEnabled = false;
        StatusText.Text = useAliyun ? "正在录音（阿里云）。约 5 秒后自动结束，也可提前点「说完了」。" : "我在听。请说短一点。";
        ReplyText.Text = "说吧。例如：打开电视、过来、喂小强。";
        try
        {
            var micState = MicrophonePermissionService.Check();
            if (micState is MicrophonePermissionState.UserPromptRequired)
            {
                StatusText.Text = "正在申请麦克风权限。";
                var permission = await MicrophonePermissionService.RequestAsync(cancellation.Token);
                CheckVoiceAvailability();
                if (permission.State is MicrophonePermissionState.Denied)
                {
                    StatusText.Text = "麦克风权限未就绪。";
                    ReplyText.Text = permission.Message;
                    return;
                }
                StatusText.Text = useAliyun ? "正在录音（阿里云）。约 5 秒后自动结束，也可提前点「说完了」。" : "我在听。请说短一点。";
                ReplyText.Text = "说吧。例如：打开电视、过来、喂小强。";
            }

            string text;
            if (useAliyun)
            {
                text = await ListenWithAliyunAsync(cancellation.Token);
            }
            else
            {
                if (missingReason is not null)
                {
                    StatusText.Text = "改用 Windows 识别。";
                    ReplyText.Text = missingReason;
                }

                text = await _voice.ListenOnceAsync(cancellation.Token, _commandPhrases());
            }

            cancellation.Token.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(text))
            {
                RecognizedText.Text = "-";
                ReplyText.Text = useAliyun
                    ? "没听清。请靠近麦克风说约 5 秒；也可提前点「说完了」。"
                    : "没听清。请靠近麦克风，说短指令；也可用上方文字输入。蓝牙耳机请确认默认输入是麦克风/免提。";
                StatusText.Text = "没有识别到清楚的话。";
                return;
            }

            ListenButton.Content = "取消";
            ListenButton.IsEnabled = true;
            await HandleTextAsync(text, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消或超时。";
            ReplyText.Text = "可以说得更短一点再试。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "语音识别不可用。";
            ReplyText.Text = ex switch
            {
                AliyunSpeechException => ex.Message,
                VoiceUnavailableException => ex.Message,
                _ => $"语音识别暂时不可用：{ex.Message}"
            };
        }
        finally
        {
            _isRecording = false;
            if (_recordStop is not null)
            {
                _recordStop.Dispose();
                _recordStop = null;
            }

            if (ReferenceEquals(_turnCancellation, cancellation)) _turnCancellation = null;
            cancellation.Dispose();
            ListenButton.Content = "开始听";
            ListenButton.IsEnabled = true;
            ManualSendButton.IsEnabled = true;
        }
    }

    private async Task<string> ListenWithAliyunAsync(CancellationToken turnToken)
    {
        var settings = _settings();
        var accessKeyId = _credentials.ReadAliyunAccessKeyId() ?? string.Empty;
        var accessKeySecret = _credentials.ReadAliyunAccessKeySecret() ?? string.Empty;

        _recordStop = new CancellationTokenSource();
        _isRecording = true;
        StatusText.Text = "正在录音（阿里云）。约 5 秒后自动结束，也可提前点「说完了」。";
        ListenButton.Content = "说完了";
        ListenButton.IsEnabled = true;

        byte[] pcm;
        try
        {
            // Only the record CTS ends capture early. Turn cancel still aborts if user closes window.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(turnToken, _recordStop.Token);
            pcm = await MicrophoneRecorder.RecordPcm16kMonoAsync(TimeSpan.FromSeconds(5), linked.Token);
        }
        finally
        {
            _isRecording = false;
            ListenButton.IsEnabled = false;
            ListenButton.Content = "识别中";
        }

        turnToken.ThrowIfCancellationRequested();
        StatusText.Text = "正在上传阿里云识别……";
        return await _aliyunSpeech.RecognizePcmAsync(
            settings.AliyunSpeechAppKey,
            accessKeyId,
            accessKeySecret,
            pcm,
            turnToken);
    }

    private bool ShouldUseAliyunSpeech(out string? missingReason)
    {
        missingReason = null;
        var settings = _settings();
        if (!settings.UseAliyunSpeech)
        {
            return false;
        }

        try
        {
            var id = _credentials.ReadAliyunAccessKeyId();
            var secret = _credentials.ReadAliyunAccessKeySecret();
            if (string.IsNullOrWhiteSpace(settings.AliyunSpeechAppKey) ||
                string.IsNullOrWhiteSpace(id) ||
                string.IsNullOrWhiteSpace(secret))
            {
                missingReason = "阿里云凭证未填全，已回退 Windows 识别。请到设置填写 AccessKey。";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            missingReason = $"读取阿里云凭证失败，已回退 Windows 识别：{ex.Message}";
            return false;
        }
    }

    private async void ManualSend_Click(object sender, RoutedEventArgs e)
    {
        if (_turnCancellation is not null) return;
        var text = ManualInputBox.Text.Trim();
        if (text.Length == 0) return;
        _turnCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var cancellation = _turnCancellation;
        ListenButton.IsEnabled = false;
        ManualSendButton.IsEnabled = false;
        try
        {
            await HandleTextAsync(text, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已停止。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "处理失败。";
            ReplyText.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_turnCancellation, cancellation)) _turnCancellation = null;
            cancellation.Dispose();
            ListenButton.IsEnabled = true;
            ManualSendButton.IsEnabled = true;
        }
    }

    private async Task HandleTextAsync(string text, CancellationToken cancellationToken)
    {
        RecognizedText.Text = text;
        StatusText.Text = "小强处理中。";
        var result = await _handleTextAsync(text, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ReplyText.Text = result.Reply;
        StatusText.Text = result.CommandExecuted ? "已执行功能。" : "已回复。";

        if (!_speakEnabled())
        {
            VoiceLog.Write("语音播报已关闭（设置）。");
            return;
        }

        StatusText.Text = result.CommandExecuted ? "已执行，正在播报。" : "正在播报回复。";
        try
        {
            await _voice.SpeakAsync(result.Reply, cancellationToken);
            StatusText.Text = result.CommandExecuted ? "已执行功能。" : "已回复。";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            VoiceLog.Write("播报失败，文字回复已显示。", ex);
            StatusText.Text = result.CommandExecuted ? "已执行功能（播报失败）。" : "已回复（播报失败）。";
        }
    }

    private async void RequestMicrophone_Click(object sender, RoutedEventArgs e)
    {
        if (_turnCancellation is not null) return;
        ListenButton.IsEnabled = false;
        ManualSendButton.IsEnabled = false;
        StatusText.Text = "正在申请麦克风权限。";
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var result = await MicrophonePermissionService.RequestAsync(cancellation.Token);
            CheckVoiceAvailability();
            StatusText.Text = result.State is MicrophonePermissionState.Allowed
                ? "麦克风权限已就绪。"
                : "需要在系统设置里允许麦克风。";
            ReplyText.Text = result.Message;
        }
        catch (Exception ex)
        {
            StatusText.Text = "申请麦克风权限失败。";
            ReplyText.Text = ex.Message;
        }
        finally
        {
            ListenButton.IsEnabled = true;
            ManualSendButton.IsEnabled = true;
        }
    }

    private void OpenSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ReplyText.Text = $"声音设置打不开：{ex.Message}";
        }
    }

    private void CancelTurn()
    {
        try { _recordStop?.Cancel(); } catch { }
        try { _turnCancellation?.Cancel(); } catch { }
        _voice.Stop();
    }

    private void CheckVoiceAvailability()
    {
        var diagnostics = VoiceService.GetDiagnostics();
        var aliyunReady = ShouldUseAliyunSpeech(out var missingReason);
        var engine = aliyunReady
            ? "阿里云一句话识别（上海）"
            : $"Windows：{diagnostics.SelectedRecognizer}";
        DiagnosticsText.Text =
            $"识别引擎：{engine}\n" +
            $"识别器：{diagnostics.Recognizers}\n" +
            $"麦克风权限：{diagnostics.MicrophonePermission}\n" +
            $"输入提示：{diagnostics.InputHint}\n" +
            $"诊断日志：{diagnostics.LogPath}";

        if (aliyunReady)
        {
            StatusText.Text = "准备听你说话。引擎：阿里云语音转文字";
            return;
        }

        if (missingReason is not null && _settings().UseAliyunSpeech)
        {
            StatusText.Text = "阿里云未就绪，可用 Windows 识别或文字输入。";
            ReplyText.Text = missingReason;
            return;
        }

        if (diagnostics.SelectedRecognizer == "无")
        {
            StatusText.Text = "语音识别不可用。";
            ReplyText.Text = "未配置阿里云，且未找到 Windows 语音识别器。请到设置填写 AccessKey，或安装中文语音包。";
            return;
        }

        StatusText.Text = $"准备听你说话。识别器：{diagnostics.SelectedRecognizer}";
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closingForExit)
        {
            CancelTurn();
            _voice.Dispose();
            return;
        }
        CancelTurn();
        e.Cancel = true;
        Hide();
    }
}
