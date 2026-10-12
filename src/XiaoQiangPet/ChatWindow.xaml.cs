using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class ChatWindow : Window
{
    private readonly DeepSeekAgentService _agent = new();
    private readonly ChatResourceService _resourceService = new();
    private readonly PetAgentToolService _agentTools;
    private readonly CredentialService _credentials;
    private readonly PetProfile _profile;
    private readonly string _skinId;
    private readonly PetGalleryService _gallery = new();
    private readonly Action<string> _showPetReply;
    private readonly List<ChatMessage> _conversation = [];
    private CancellationTokenSource? _requestCancellation;
    private bool _isGenerating;
    private bool _allowClose;
    private int _lastTurnVisualCount;
    private bool _isComposing;
    private DocumentTaskWindow? _documentTasks;
    private readonly Action _openAgentCenter;
    private void AgentCenter_Click(object sender, RoutedEventArgs e) => _openAgentCenter();
    private void Plan_Click(object sender, RoutedEventArgs e) => PlanHub.Open();

    private void DocumentTask_Click(object sender, RoutedEventArgs e)
    {
        _documentTasks ??= new DocumentTaskWindow(_credentials);
        if (!_documentTasks.IsVisible) _documentTasks.Show();
        if (_documentTasks.WindowState == WindowState.Minimized) _documentTasks.WindowState = WindowState.Normal;
        _documentTasks.Activate();
    }

    public ChatWindow(
        CredentialService credentials,
        PetProfile profile,
        string skinId,
        Action<string> showPetReply,
        IReadOnlyList<PetVoiceCommand> commands,
        Action openAgentCenter)
    {
        InitializeComponent();
        _credentials = credentials;
        _profile = profile.Clone();
        _skinId = skinId;
        _showPetReply = showPetReply;
        _openAgentCenter = openAgentCenter;
        _agentTools = new PetAgentToolService(_resourceService, commands);
        Title = $"和{_profile.Name}聊天";
        PetNameText.Text = _profile.Name;
        AddMessage(_profile.Name, "有事可以说。我正好没在忙。", isUser: false);
        Loaded += (_, _) => FocusInputWhenActive();
        Activated += (_, _) => FocusInputWhenActive();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _isComposing) return;
            e.Handled = true;
            Hide();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(InputBox, (_, _) => _isComposing = true);
        TextCompositionManager.AddPreviewTextInputHandler(InputBox, (_, _) => _isComposing = false);
        InputBox.LostKeyboardFocus += (_, _) => _isComposing = false;
        SetGenerating(false);
    }

    public void BringForward()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        FocusInputWhenActive();
    }

    private void FocusInputWhenActive()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_allowClose || !IsVisible || !IsActive || WindowState == WindowState.Minimized) return;
            InputBox.Focus();
            Keyboard.Focus(InputBox);
        }));
    }

    public void CloseForExit()
    {
        _allowClose = true;
        _documentTasks?.CloseForExit();
        _requestCancellation?.Cancel();
        _resourceService.Dispose();
        Close();
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (_isComposing || e.Key == Key.ImeProcessed) return;
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        await SendAsync();
    }

    private async Task SendAsync(string? retryInput = null)
    {
        if (_allowClose) return;
        if (_isGenerating)
        {
            InputStatusText.Text = "正在处理上一条消息，可继续编辑或先停止。";
            return;
        }
        var input = retryInput ?? InputBox.Text.Trim();
        if (input.Length == 0) return;

        if (PlanHub.IsPlanRequest(input))
        {
            if (retryInput is null) InputBox.Clear();
            AddMessage("你", input, isUser: true);
            var viewOnly = input is "日常计划" or "今日计划" or "我的计划" or "打开计划";
            AddMessage(_profile.Name, viewOnly ? "打开计划清单了。" : "已打开计划草稿，请核对时间、重复规则和步骤后确认保存。尚未执行任何任务。", isUser: false);
            PlanHub.Open(viewOnly ? null : input);
            return;
        }

        if (_gallery.TryMatchRequest(input, _skinId, out var galleryItem) && galleryItem is not null)
        {
            if (retryInput is null) InputBox.Clear();
            AddMessage("你", input, isUser: true);
            var reply = $"找到了。这张叫《{galleryItem.Title}》。";
            AddMessage(_profile.Name, reply, isUser: false);
            AddGalleryMessage(galleryItem);
            _conversation.Add(new ChatMessage("user", input));
            _conversation.Add(new ChatMessage("assistant", reply + " " + galleryItem.Caption));
            TrimConversation();
            StatusText.Text = "本地相册 · 已发送";
            _showPetReply(reply);
            _lastTurnVisualCount = 3;
            return;
        }

        if (retryInput is null) InputBox.Clear();
        var turnVisualStart = MessagePanel.Children.Count;
        _conversation.Add(new ChatMessage("user", input));
        AddMessage("你", input, isUser: true);
        var replyText = AddMessage(_profile.Name, string.Empty, isUser: false);

        SetGenerating(true);
        _requestCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        try
        {
            var progress = new Progress<string>(ShowProgress);
            var directAction = await _agentTools.TryExecuteExplicitActionAsync(input, progress, _requestCancellation.Token);
            AgentReplyResult result;
            if (directAction is not null)
            {
                result = new AgentReplyResult(
                    directAction.Summary,
                    [new AgentToolTrace(directAction.Name, directAction.Succeeded, directAction.Summary)],
                    directAction.Evidence,
                    directAction.Verified);
            }
            else
            {
                string? apiKey;
                try
                {
                    apiKey = _credentials.ReadApiKey();
                }
                catch (Exception ex)
                {
                    throw new DeepSeekException($"无法读取 API Key：{ex.Message}", 0);
                }
                if (string.IsNullOrWhiteSpace(apiKey))
                    throw new DeepSeekException("请先在设置中填写 DeepSeek API Key。", 0);

                result = await _agent.ReplyAsync(
                    apiKey,
                    _profile,
                    _conversation,
                    _agentTools,
                    progress,
                    _requestCancellation.Token);
            }

            _requestCancellation.Token.ThrowIfCancellationRequested();
            if (_allowClose) return;
            replyText.Text = result.Reply;
            AddExecutionDetails(result);
            _conversation.Add(new ChatMessage("assistant", result.Reply));
            TrimConversation();
            _showPetReply(result.Reply);
            StatusText.Text = result.Verified ? "在线 · 已核对真实结果" : "在线";
            ShowCompletedTrace(result);
        }
        catch (OperationCanceledException)
        {
            var stopped = _requestCancellation?.IsCancellationRequested == true && StopButton.IsEnabled == false;
            replyText.Text = stopped ? "已停止。" : "请求超时，请稍后重试。";
            StatusText.Text = stopped ? "已停止" : "请求超时";
            ToolTraceText.Text = "本轮已结束；此前已经执行的操作不会自动撤销。";
        }
        catch (DeepSeekException ex)
        {
            replyText.Text = ex.Message;
            replyText.Foreground = new SolidColorBrush(Color.FromRgb(170, 58, 50));
            StatusText.Text = "请求失败";
        }
        catch (HttpRequestException)
        {
            replyText.Text = "网络连接失败，请检查网络后再试。";
            replyText.Foreground = new SolidColorBrush(Color.FromRgb(170, 58, 50));
            StatusText.Text = "网络不可用";
        }
        catch (Exception)
        {
            replyText.Text = "聊天暂时出了点问题，请稍后再试。";
            replyText.Foreground = new SolidColorBrush(Color.FromRgb(170, 58, 50));
            StatusText.Text = "请求失败";
        }
        finally
        {
            _lastTurnVisualCount = MessagePanel.Children.Count - turnVisualStart;
            _requestCancellation?.Dispose();
            _requestCancellation = null;
            SetGenerating(false);
            // Do not steal focus when a reply finishes in the background.
        }
    }

    private void ShowProgress(string status)
    {
        if (_allowClose || !_isGenerating || _requestCancellation?.IsCancellationRequested != false) return;
        StatusText.Text = status;
        ToolTraceText.Text = status;
        ToolTraceText.Visibility = Visibility.Visible;
    }

    private void ShowCompletedTrace(AgentReplyResult result)
    {
        if (result.Traces.Count == 0)
        {
            ToolTraceText.Visibility = Visibility.Collapsed;
            return;
        }

        var succeeded = result.Traces.Count(trace => trace.Succeeded);
        ToolTraceText.Text = $"已完成 {succeeded}/{result.Traces.Count} 个工具步骤";
        ToolTraceText.Visibility = Visibility.Visible;
    }

    private void AddExecutionDetails(AgentReplyResult result)
    {
        if (result.Traces.Count == 0 && result.Evidence.Count == 0) return;

        var lines = new List<string>();
        foreach (var trace in result.Traces.Take(6))
            lines.Add($"{(trace.Succeeded ? "已执行" : "未完成")} · {trace.Name}：{trace.Summary}");
        foreach (var item in result.Evidence.Take(8))
            lines.Add($"来源 · {item.Kind} · {item.Label}：{item.Source}");

        var text = new TextBlock
        {
            Text = string.Join(Environment.NewLine, lines),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(91, 96, 101))
        };
        MessagePanel.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(218, 214, 204)),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(9, 4, 8, 4),
            Margin = new Thickness(2, -7, 30, 12),
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 360,
            Child = text
        });
        MessageScroll.ScrollToEnd();
    }

    private void TrimConversation()
    {
        while (_conversation.Count > 40) _conversation.RemoveAt(0);
        var characters = _conversation.Sum(message => message.Content.Length);
        while (_conversation.Count > 2 && characters > 75_000)
        {
            characters -= _conversation[0].Content.Length;
            _conversation.RemoveAt(0);
        }
    }

    private TextBlock AddMessage(string speaker, string content, bool isUser)
    {
        var text = new TextBlock
        {
            Text = content,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(47, 51, 56))
        };
        var bubble = new Border
        {
            Background = new SolidColorBrush(isUser ? Color.FromRgb(231, 238, 242) : Color.FromRgb(239, 235, 225)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(207, 205, 199)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            MaxWidth = 320,
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Child = text
        };
        var block = new StackPanel
        {
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12)
        };
        block.Children.Add(new TextBlock
        {
            Text = speaker,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(104, 112, 120)),
            Margin = new Thickness(2, 0, 2, 4),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
        });
        block.Children.Add(bubble);
        MessagePanel.Children.Add(block);
        MessageScroll.ScrollToEnd();
        return text;
    }

    private void AddGalleryMessage(PetGalleryItem item)
    {
        var content = new StackPanel();
        content.Children.Add(new Image
        {
            Source = item.Image,
            Width = 300,
            Height = 300,
            Stretch = Stretch.UniformToFill
        });
        content.Children.Add(new TextBlock
        {
            Text = item.Caption,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(10, 8, 10, 9),
            Foreground = new SolidColorBrush(Color.FromRgb(47, 51, 56))
        });
        MessagePanel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(239, 235, 225)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(207, 205, 199)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            MaxWidth = 322,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, -6, 0, 12),
            Child = content
        });
        MessageScroll.ScrollToEnd();
    }

    private void SetGenerating(bool value)
    {
        _isGenerating = value;
        SendButton.IsEnabled = !value;
        RegenerateButton.IsEnabled = !value && _conversation.Any(message => message.Role == "user");
        ClearButton.IsEnabled = !value;
        StopButton.IsEnabled = value;
        StopButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        InputStatusText.Text = value ? "正在回复，可继续编辑下一条消息。" : string.Empty;
        StatusText.Text = value ? $"{_profile.Name}正在想……" : StatusText.Text;
    }

    private void ShowError(string message)
    {
        AddMessage(_profile.Name, message, isUser: false).Foreground = new SolidColorBrush(Color.FromRgb(170, 58, 50));
        StatusText.Text = "需要设置";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        StopButton.IsEnabled = false;
        _requestCancellation?.Cancel();
        InputStatusText.Text = "正在停止，请稍候。";
    }

    private async void Regenerate_Click(object sender, RoutedEventArgs e)
    {
        if (_isGenerating) return;
        var userIndex = _conversation.FindLastIndex(message => message.Role == "user");
        if (userIndex < 0) return;
        if (MessageBox.Show(this, "重新回答会重新处理上一条请求，也可能再次执行其中的操作。继续吗？", "重新回答",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var input = _conversation[userIndex].Content;
        _conversation.RemoveRange(userIndex, _conversation.Count - userIndex);
        for (var i = 0; i < _lastTurnVisualCount && MessagePanel.Children.Count > 1; i++)
        {
            MessagePanel.Children.RemoveAt(MessagePanel.Children.Count - 1);
        }
        _lastTurnVisualCount = 0;
        await SendAsync(input);
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_isGenerating) return;
        _conversation.Clear();
        _agentTools.ResetSession();
        _lastTurnVisualCount = 0;
        MessagePanel.Children.Clear();
        AddMessage(_profile.Name, "忘掉了。重新说吧。", isUser: false);
        StatusText.Text = "在线";
        ToolTraceText.Text = string.Empty;
        ToolTraceText.Visibility = Visibility.Collapsed;
        SetGenerating(false);
        FocusInputWhenActive();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        Hide();
    }
}
