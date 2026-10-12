using System.Globalization;
using System.IO;
using System.Speech.Recognition;
using System.Speech.Synthesis;

namespace XiaoQiangPet.Services;

public sealed class VoiceService : IDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _listenGate = new(1, 1);
    private readonly SemaphoreSlim _speakGate = new(1, 1);
    private readonly SpeechSynthesizer _speaker = new();
    private SpeechRecognitionEngine? _activeRecognizer;
    private CancellationTokenSource? _activeListenStop;
    private CancellationTokenSource? _activeSpeakStop;
    private bool _disposed;

    public async Task<string> ListenOnceAsync(
        CancellationToken cancellationToken,
        IReadOnlyList<string>? commandPhrases = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _listenGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        SpeechRecognitionEngine? recognizer = null;
        CancellationTokenSource? sessionStop = null;
        EventHandler<RecognizeCompletedEventArgs>? completedHandler = null;

        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            sessionStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_stateLock)
            {
                _activeListenStop = sessionStop;
            }

            VoiceLog.Write("开始初始化语音识别会话。");
            var phrases = commandPhrases;
            var createTask = Task.Run(() => CreateRecognizer(phrases));
            try
            {
                recognizer = await createTask.WaitAsync(sessionStop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _ = createTask.ContinueWith(
                    task =>
                    {
                        if (task.Status == TaskStatus.RanToCompletion) SafeDisposeRecognizer(task.Result);
                        _ = task.Exception;
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                throw;
            }
            lock (_stateLock)
            {
                _activeRecognizer = recognizer;
            }

            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            completedHandler = (_, args) =>
            {
                if (args.Cancelled || sessionStop.IsCancellationRequested)
                {
                    completion.TrySetCanceled(sessionStop.Token);
                }
                else if (args.Error is not null)
                {
                    completion.TrySetException(ToVoiceException(args.Error));
                }
                else
                {
                    completion.TrySetResult(PickBestText(args.Result));
                }
            };

            recognizer.RecognizeCompleted += completedHandler;
            using var cancellationRegistration = sessionStop.Token.Register(() =>
            {
                completion.TrySetCanceled(sessionStop.Token);
                QueueRecognizerCancel(recognizer);
            });

            try
            {
                await Task.Run(() => recognizer.RecognizeAsync(RecognizeMode.Single))
                    .WaitAsync(sessionStop.Token)
                    .ConfigureAwait(false);
                VoiceLog.Write($"语音识别会话已启动。识别器={recognizer.RecognizerInfo.Culture.Name}");
            }
            catch (Exception ex)
            {
                throw ToVoiceException(ex);
            }

            var result = await completion.Task.WaitAsync(sessionStop.Token).ConfigureAwait(false);
            VoiceLog.Write(result.Length == 0 ? "语音识别完成，但没有文本。" : $"语音识别完成。长度={result.Length}");
            return result;
        }
        catch (OperationCanceledException)
        {
            VoiceLog.Write("语音识别会话已取消或超时。");
            throw;
        }
        catch (Exception ex)
        {
            VoiceLog.Write("语音识别失败。", ex);
            throw ex is VoiceUnavailableException ? ex : ToVoiceException(ex);
        }
        finally
        {
            if (recognizer is not null && completedHandler is not null)
            {
                recognizer.RecognizeCompleted -= completedHandler;
            }

            lock (_stateLock)
            {
                if (ReferenceEquals(_activeRecognizer, recognizer)) _activeRecognizer = null;
                if (ReferenceEquals(_activeListenStop, sessionStop)) _activeListenStop = null;
            }

            sessionStop?.Dispose();
            if (recognizer is not null)
            {
                var disposeTask = Task.Run(() => SafeDisposeRecognizer(recognizer));
                if (await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false) != disposeTask)
                {
                    VoiceLog.Write("语音识别器清理超过 2 秒，已转入后台清理。");
                }
            }
            _listenGate.Release();
        }
    }

    public async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(text)) return;

        await _speakGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        CancellationTokenSource? sessionStop = null;
        EventHandler<SpeakCompletedEventArgs>? completedHandler = null;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            sessionStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_stateLock)
            {
                _activeSpeakStop = sessionStop;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            completedHandler = (_, args) =>
            {
                if (args.Cancelled || sessionStop.IsCancellationRequested)
                {
                    completion.TrySetCanceled(sessionStop.Token);
                }
                else if (args.Error is not null)
                {
                    completion.TrySetException(args.Error);
                }
                else
                {
                    completion.TrySetResult();
                }
            };

            _speaker.SpeakCompleted += completedHandler;
            using var cancellationRegistration = sessionStop.Token.Register(() =>
            {
                completion.TrySetCanceled(sessionStop.Token);
                QueueSpeakerCancel();
            });
            _speaker.SpeakAsync(TrimForSpeech(text));
            await completion.Task.WaitAsync(sessionStop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            VoiceLog.Write("语音朗读失败。", ex);
            throw new VoiceUnavailableException($"语音朗读暂时不可用：{ex.Message}", ex);
        }
        finally
        {
            if (completedHandler is not null) _speaker.SpeakCompleted -= completedHandler;
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeSpeakStop, sessionStop)) _activeSpeakStop = null;
            }
            sessionStop?.Dispose();
            _speakGate.Release();
        }
    }

    public void Stop()
    {
        CancellationTokenSource? listenStop;
        CancellationTokenSource? speakStop;
        SpeechRecognitionEngine? recognizer;
        lock (_stateLock)
        {
            listenStop = _activeListenStop;
            speakStop = _activeSpeakStop;
            recognizer = _activeRecognizer;
        }

        TryCancel(listenStop);
        TryCancel(speakStop);
        if (recognizer is not null) QueueRecognizerCancel(recognizer);
        QueueSpeakerCancel();
    }

    private static RecognizerInfo? SelectRecognizer()
    {
        var recognizers = SpeechRecognitionEngine.InstalledRecognizers().ToList();
        if (recognizers.Count == 0) return null;

        return recognizers.FirstOrDefault(info => string.Equals(info.Culture.Name, "zh-CN", StringComparison.OrdinalIgnoreCase))
               ?? recognizers.FirstOrDefault(info => string.Equals(info.Culture.Name, CultureInfo.InstalledUICulture.Name, StringComparison.OrdinalIgnoreCase))
               ?? recognizers.FirstOrDefault(info => info.Culture.TwoLetterISOLanguageName == "zh")
               ?? recognizers[0];
    }

    public static VoiceDiagnostics GetDiagnostics()
    {
        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers().ToList();
            var selected = SelectRecognizer();
            var recognizerText = recognizers.Count == 0
                ? "未找到 Windows 语音识别器（通常需要安装中文语音识别包）"
                : string.Join("；", recognizers.Select(info => $"{info.Culture.Name} {info.Description}"));
            var micState = MicrophonePermissionService.Check();
            var hasZhCn = recognizers.Any(info =>
                string.Equals(info.Culture.Name, "zh-CN", StringComparison.OrdinalIgnoreCase)
                || info.Culture.TwoLetterISOLanguageName == "zh");
            var inputHint = hasZhCn
                ? "说短句、靠近麦；蓝牙请选“耳机麦克风/免提”作默认输入。本机听写较弱，优先说菜单里的指令词（如打开电视、换台、过来）。"
                : "当前没有中文语音识别器。请到 Windows 设置 > 时间和语言 > 语音 / 语言，安装中文（简体）语音识别包，否则只能听到播报、无法听懂说话。";
            return new VoiceDiagnostics(
                recognizerText,
                selected is null ? "无" : $"{selected.Culture.Name} {selected.Description}",
                MicrophonePermissionService.Describe(micState),
                inputHint,
                VoiceLog.LogPath);
        }
        catch (Exception ex)
        {
            VoiceLog.Write("读取语音诊断失败。", ex);
            return new VoiceDiagnostics("读取失败", "无", "未知", ex.Message, VoiceLog.LogPath);
        }
    }

    private static SpeechRecognitionEngine CreateRecognizer(IReadOnlyList<string>? commandPhrases)
    {
        var recognizerInfo = SelectRecognizer()
            ?? throw new VoiceUnavailableException("未找到可用的 Windows 语音识别器。请在系统设置中安装中文语音识别包。");
        SpeechRecognitionEngine? recognizer = null;
        try
        {
            recognizer = new SpeechRecognitionEngine(recognizerInfo);
            // 中文自由听写在桌面 SAPI 上很弱；先加载指令语法，再挂听写兜底。
            var phraseCount = LoadCommandGrammar(recognizer, recognizerInfo.Culture, commandPhrases);
            try
            {
                var dictation = new DictationGrammar
                {
                    Name = "dictation",
                    Weight = 0.55f
                };
                recognizer.LoadGrammar(dictation);
            }
            catch (Exception ex)
            {
                VoiceLog.Write("加载听写语法失败，仅使用指令语法。", ex);
                if (phraseCount == 0) throw;
            }

            // 给蓝牙麦和慢语速留足起止静音时间，减少“还没说完就结束 / 一直等超时”。
            recognizer.InitialSilenceTimeout = TimeSpan.FromSeconds(10);
            recognizer.BabbleTimeout = TimeSpan.FromSeconds(6);
            recognizer.EndSilenceTimeout = TimeSpan.FromMilliseconds(1200);
            recognizer.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(1800);
            recognizer.SetInputToDefaultAudioDevice();
            VoiceLog.Write($"识别器就绪：{recognizerInfo.Culture.Name}，指令词={phraseCount}");
            return recognizer;
        }
        catch (Exception ex)
        {
            recognizer?.Dispose();
            if (ex is NullReferenceException)
            {
                throw new VoiceUnavailableException(
                    "Windows 语音识别组件初始化失败。若刚升级到 .NET 8 版，请确认使用适配的 System.Speech；同时检查默认录音设备是否可用。",
                    ex);
            }
            throw new VoiceUnavailableException($"Windows 语音识别初始化失败：{ex.Message}", ex);
        }
    }

    private static int LoadCommandGrammar(
        SpeechRecognitionEngine recognizer,
        CultureInfo culture,
        IReadOnlyList<string>? commandPhrases)
    {
        var phrases = (commandPhrases ?? [])
            .Concat(DefaultCommandPhrases)
            .Select(phrase => phrase.Trim())
            .Where(phrase => phrase.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(120)
            .ToArray();
        if (phrases.Length == 0) return 0;

        try
        {
            var choices = new Choices(phrases);
            var builder = new GrammarBuilder { Culture = culture };
            builder.Append(choices);
            var grammar = new Grammar(builder)
            {
                Name = "pet-commands",
                Priority = 127,
                Weight = 1.0f
            };
            recognizer.LoadGrammar(grammar);
            return phrases.Length;
        }
        catch (Exception ex)
        {
            VoiceLog.Write("加载指令语法失败。", ex);
            return 0;
        }
    }

    private static readonly string[] DefaultCommandPhrases =
    [
        "打开电视", "看电视", "小电视", "打开小电视", "换台", "换节目", "下一个节目",
        "下五子棋", "打开五子棋", "五子棋", "聊天", "打开聊天", "打开设置", "设置",
        "过来", "小强过来", "睡觉", "去睡觉", "喂小强", "吃饭", "静音", "开启声音",
        "打开微信", "微信截图", "切换音乐", "下一首", "切歌", "新建文件夹"
    ];

    private static string PickBestText(RecognitionResult? result)
    {
        if (result is null) return string.Empty;

        var primary = result.Text?.Trim() ?? string.Empty;
        if (primary.Length > 0 && result.Confidence >= 0.35f) return primary;

        var alternate = result.Alternates?
            .OrderByDescending(item => item.Confidence)
            .Select(item => item.Text?.Trim() ?? string.Empty)
            .FirstOrDefault(text => text.Length > 0);
        if (!string.IsNullOrEmpty(alternate)) return alternate;

        return primary;
    }

    private static Exception ToVoiceException(Exception ex)
    {
        if (ex is VoiceUnavailableException) return ex;
        if (ex is NullReferenceException)
        {
            return new VoiceUnavailableException(
                "Windows 语音识别组件初始化失败（常见于 .NET 8 误用旧版 System.Speech）。也请确认默认录音设备可用。",
                ex);
        }
        return new VoiceUnavailableException($"Windows 语音识别失败：{ex.Message}", ex);
    }

    private static void QueueRecognizerCancel(SpeechRecognitionEngine recognizer)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { recognizer.RecognizeAsyncCancel(); } catch { }
        });
    }

    private void QueueSpeakerCancel()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { _speaker.SpeakAsyncCancelAll(); } catch { }
        });
    }

    private static void SafeDisposeRecognizer(SpeechRecognitionEngine recognizer)
    {
        try { recognizer.RecognizeAsyncCancel(); } catch { }
        try { recognizer.Dispose(); } catch { }
    }

    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        try { cancellation?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private static string TrimForSpeech(string text)
    {
        var compact = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= 120 ? compact : compact[..120];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { _speaker.Dispose(); } catch { }
        });
    }
}

internal static class VoiceLog
{
    private static readonly object FileLock = new();
    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "XiaoQiangPet",
        "logs",
        "voice.log");

    public static void Write(string message, Exception? exception = null)
    {
        var details = exception is null ? string.Empty : $" {exception.GetType().Name}: {exception.Message}";
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{details}{Environment.NewLine}";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                lock (FileLock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                    File.AppendAllText(LogPath, line);
                }
            }
            catch
            {
                // Diagnostics must never affect the pet process.
            }
        });
    }
}

public sealed class VoiceUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed record VoiceDiagnostics(
    string Recognizers,
    string SelectedRecognizer,
    string MicrophonePermission,
    string InputHint,
    string LogPath);
