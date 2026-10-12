using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;
using Point = System.Windows.Point;

namespace XiaoQiangPet;

public partial class MainWindow : Window
{
    private const int WmTrayIcon = 0x8001;

    private readonly SettingsService _settingsService = new();
    private readonly CredentialService _credentials = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _random = new();
    private readonly BehaviorScheduler _behaviorScheduler;
    private readonly PhraseService _phrases;
    private readonly DesktopActionService _desktopActions = new();
    private readonly DesktopWorkAreaService _desktopWorkAreas = new();
    private readonly PetCommandRouter _voiceRouter = new();
    private readonly DeepSeekService _voiceDeepSeek = new();
    private Dictionary<string, BitmapImage> _images = new();
    private Dictionary<string, byte[]> _alphaMasks = new();
    private CancellationTokenSource? _skinLoadCancellation;
    private Task _saveTask = Task.CompletedTask;
    private ContextMenu _trayMenu = new();
    private IntPtr _trayIconHandle;
    private bool _trayIconAdded;
    private readonly SoundService _sound;
    private AppSettings _settings;
    private PetSkinDefinition _skin;
    private readonly PetSnapshot _pet;
    private PetProfile _profile;
    private BehaviorPreferences _behavior;
    private PetState _state = PetState.Idle;
    private TimeSpan _lastTick;
    private TimeSpan _lastRender;
    private TimeSpan _nextRender;
    private bool _renderingAttached;
    private TimeSpan _stateUntil;
    private DateTime _bubbleUntil = DateTime.MinValue;
    private DateTime _nextDecision = DateTime.Now.AddSeconds(4);
    private DateTime _nextSave = DateTime.Now.AddSeconds(15);
    private DateTime _nextBlink = DateTime.Now.AddSeconds(7);
    private DateTime? _blinkStartedAt;
    private TimeSpan _stateStartedAt;
    private int _frameIndex;
    private bool _facingRight = true;
    private bool _dragging;
    private bool _isGrounded;
    private int _groundContactY = 255;
    private Dictionary<string, double> _frameScales = new(StringComparer.Ordinal);
    private bool _isExiting;
    private Point _mouseDownScreen;
    private Point _windowAtMouseDown;
    private double? _followTargetX;
    private double _velocityX;
    private double _walkDistance;
    private string _currentFrame = string.Empty;
    private string? _pendingFrame;
    private DateTime _frameTransitionStartedAt;
    private bool _frameTransitionSwapped;
    private ChatWindow? _chatWindow;
    private VoiceWindow? _voiceWindow;
    private GomokuWindow? _gomokuWindow;
    private StoryWindow? _storyWindow;
    private AgentCenterWindow? _agentCenterWindow;

    private void OpenStory()
    {
        if (_storyWindow == null) {
            _storyWindow = AuxiliaryWindowPolicy.Configure(new StoryWindow(_profile, _settings.SkinId));
            _storyWindow.Closed += (_, _) => _storyWindow = null;
        }
        _storyWindow.Show();
        if (_storyWindow.WindowState == WindowState.Minimized) _storyWindow.WindowState = WindowState.Normal;
        _storyWindow.Activate();
    }

    private void OpenAgentCenter()
    {
        if (_agentCenterWindow is null)
        {
            _agentCenterWindow = AuxiliaryWindowPolicy.Configure(new AgentCenterWindow(_credentials, _profile, _settings.SkinId, OpenStory));
            _agentCenterWindow.Closed += (_, _) => _agentCenterWindow = null;
        }
        _agentCenterWindow.Show();
        if (_agentCenterWindow.WindowState == WindowState.Minimized) _agentCenterWindow.WindowState = WindowState.Normal;
        _agentCenterWindow.Activate();
    }
    private TvWindow? _tvWindow;
    private DateTime _lastPetAt = DateTime.MinValue;
    private int _petStreak;
    private TimeSpan _nextBackflip;
    private TimeSpan _nextManualBackflip;

    public MainWindow()
    {
        InitializeComponent();
        var data = _settingsService.Load();
        _settings = data.Settings;
        _skin = PetSkinService.Get(_settings.SkinId);
        _settings.SkinId = _skin.Id;
        _pet = data.Pet;
        _profile = data.Profile;
        _behavior = data.Behavior;
        _behaviorScheduler = new BehaviorScheduler(_random);
        _phrases = new PhraseService(_random);
        _sound = new SoundService(() => _settings.SoundEnabled, () => _settings.Volume);
        Topmost = _settings.AlwaysOnTop;
        LoadImages();
        BuildContextMenu();
        _trayMenu = BuildTrayMenu();

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _timer.Tick += Tick;
        PlanHub.Notification += ShowPlanNotice;
        Closed += (_, _) => PlanHub.Notification -= ShowPlanNotice;
    }

    private void ShowPlanNotice(string message)
    {
        ShowPhrase(message, 12000);
        if (!_trayIconAdded) return;
        var data = CreateTrayData(new WindowInteropHelper(this).Handle);
        data.Flags = 0x10;
        data.InfoTitle = "日常计划";
        data.Info = message.Length > 250 ? message[..250] : message;
        data.InfoFlags = 1;
        ShellNotifyIcon(1, ref data);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        RestorePosition();
        SetState(PetState.Idle);
        UpdateCompanionRecord();
        var away = DateTime.Now - _pet.LastSeenAt;
        ShowPhrase(_behavior.WelcomeBack && away > TimeSpan.FromHours(2)
            ? _phrases.WelcomeBack(_profile, away)
            : $"我是{_profile.Name}。我只是刚好待在这里。", 2600);
        _lastTick = _clock.Elapsed;
        AttachRendering();
        _timer.Start();
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        if ((now - _lastTick).TotalSeconds > 1)
            PetRuntimeDiagnostics.Record($"ui-gap-ms={(now - _lastTick).TotalMilliseconds:F0} state={_state}");
        var delta = Math.Clamp((now - _lastTick).TotalSeconds, 0, 0.25);
        _lastTick = now;

        UpdateNeeds(delta);
        UpdateState();

        if (DateTime.Now >= _bubbleUntil) SpeechBubble.Visibility = Visibility.Collapsed;
        if (DateTime.Now >= _nextSave)
        {
            Save();
            _nextSave = DateTime.Now.AddSeconds(15);
        }
        UpdateTimerRate();
    }

    private void UpdateNeeds(double delta)
    {
        var activityDrain = _state == PetState.Playing ? 0.05 : _state is PetState.Walking or PetState.Following ? 0.02 : 0.01;
        _pet.Hunger = Math.Clamp(_pet.Hunger + delta * (_state == PetState.Playing ? 0.026 : 0.018), 0, 100);
        _pet.Energy = Math.Clamp(_pet.Energy - delta * (_state == PetState.Sleeping ? -0.12 : activityDrain), 0, 100);
        _pet.Mood = Math.Clamp(_pet.Mood + delta * (_state == PetState.Playing ? 0.018 : -0.003), 0, 100);
    }

    private void UpdateTimerRate()
    {
        var milliseconds = !IsVisible
            ? 250
            : 100;
        if (Math.Abs(_timer.Interval.TotalMilliseconds - milliseconds) > 1)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    private void UpdateState()
    {
        if (_state == PetState.Dragged) return;

        if (IsStationaryPlay || _state is PetState.Petted or PetState.Landing or PetState.Eating or PetState.Grooming or
            PetState.Watching or PetState.SeekingAttention or PetState.Stretching or PetState.Singing or PetState.Backflip)
        {
            if (_clock.Elapsed >= _stateUntil) SetState(PetState.Idle);
            return;
        }

        if (_state == PetState.Sleeping)
        {
            if (_pet.Energy >= 96 || _clock.Elapsed >= _stateUntil)
            {
                _sound.Play(SoundCue.Meow);
                ShowPhrase("睡醒了。大概。", 1800);
                SetState(PetState.Idle);
            }
            return;
        }

        if (_state is PetState.Walking or PetState.Following or PetState.Playing)
        {
            if (_clock.Elapsed >= _stateUntil)
            {
                SetState(PetState.Idle);
            }
            return;
        }

        if (DateTime.Now < _nextDecision) return;
        MakeDecision();
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        var frameInterval = IsLocomotion(_state) || _state == PetState.Backflip ? 1.0 / 60 : 1.0 / 30;
        if ((now - _nextRender).TotalMilliseconds < -1) return;
        _nextRender += TimeSpan.FromSeconds(frameInterval);
        if (_nextRender < now) _nextRender = now + TimeSpan.FromSeconds(frameInterval);
        var delta = Math.Clamp((now - _lastRender).TotalSeconds, 0, 0.05);
        _lastRender = now;
        if (!IsVisible) return;
        var started = Stopwatch.GetTimestamp();
        UpdateMovement(delta);
        UpdateAnimation(now.TotalSeconds);
        var duration = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (duration > 50) PetRuntimeDiagnostics.Record($"render-ms={duration:F0} state={_state}");
    }

    private void UpdateMovement(double delta)
    {
        if (!IsLocomotion(_state)) return;

        var target = _followTargetX ?? (_facingRight
            ? SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width
            : SystemParameters.VirtualScreenLeft);
        var distance = target - Left;
        if (Math.Abs(distance) < 1.5 && Math.Abs(_velocityX) < 8)
        {
            Left = target;
            SetState(PetState.Idle);
            return;
        }

        var direction = Math.Sign(distance);
        var maxSpeed = _state switch
        {
            PetState.Following => 105.0,
            PetState.Playing => 118.0,
            _ => 76.0
        };
        var desiredSpeed = direction * Math.Min(maxSpeed, Math.Sqrt(2 * 210 * Math.Abs(distance)));
        _velocityX = MoveTowards(_velocityX, desiredSpeed, 185 * delta);
        if (Math.Abs(_velocityX) > 4) _facingRight = _velocityX > 0;

        var nextLeft = Left + _velocityX * delta;
        if (Math.Sign(target - Left) != Math.Sign(target - nextLeft))
        {
            Left = target;
            _velocityX = 0;
            SetState(PetState.Idle);
            return;
        }

        _walkDistance += Math.Abs(nextLeft - Left);
        Left = nextLeft;
        if (_isGrounded) Top = GroundedTop(CurrentWorkArea());
        ClampToVisibleArea();
    }

    private void MakeDecision()
    {
        _nextDecision = DateTime.Now + _behaviorScheduler.NextDecisionDelay(_profile, _behavior);
        var action = _behaviorScheduler.Choose(DateTime.Now, _profile, _behavior, _pet, _settings.MovementEnabled);
        ExecuteBehavior(action);
    }

    private void ExecuteBehavior(BehaviorAction action)
    {
        switch (action)
        {
            case BehaviorAction.Walk:
                StartWalk(PetState.Walking, 150, 390);
                break;
            case BehaviorAction.Groom:
                SetState(PetState.Grooming, 3.2);
                if (_random.NextDouble() < 0.45) ShowPhrase(_phrases.ForAction(action, _profile, _pet), 2100);
                break;
            case BehaviorAction.Sleep:
                Sleep();
                break;
            case BehaviorAction.ObserveCursor:
                GetCursorPos(out var cursor);
                var source = PresentationSource.FromVisual(this);
                var scale = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1;
                _facingRight = cursor.X * scale > Left + Width / 2;
                SetState(PetState.Watching, 3.1);
                ShowPhrase(_phrases.ForAction(action, _profile, _pet), 2200);
                break;
            case BehaviorAction.SeekAttention:
                SetState(PetState.SeekingAttention, 2.8);
                RunAttentionNudge();
                ShowPhrase(_phrases.ForAction(action, _profile, _pet), 2500);
                break;
            case BehaviorAction.Play:
                if (_random.NextDouble() < 0.18 && TryBackflip()) break;
                StartPlay();
                ShowPhrase(_phrases.ForAction(action, _profile, _pet), 2000);
                break;
            case BehaviorAction.Stretch:
                SetState(PetState.Stretching, 2.4);
                ShowPhrase(_phrases.ForAction(action, _profile, _pet), 1900);
                break;
            case BehaviorAction.Sing:
                Sing();
                break;
            case BehaviorAction.Greet:
                SetState(PetState.Idle);
                ShowPhrase(_random.NextDouble() < 0.45 ? _phrases.HobbyThought(_profile) : _phrases.ForAction(action, _profile, _pet), 2600);
                break;
            default:
                SetState(PetState.Idle);
                break;
        }
    }

    private void StartWalk(PetState state, double minimumDistance, double maximumDistance)
    {
        var workArea = CurrentWorkArea();
        var min = workArea.Left;
        var max = Math.Max(min, workArea.Right - Width);
        var direction = _random.Next(2) == 0 ? -1 : 1;
        var distance = minimumDistance + _random.NextDouble() * (maximumDistance - minimumDistance);
        var target = Math.Clamp(Left + direction * distance, min, max);
        if (Math.Abs(target - Left) < 65) target = Math.Clamp(Left - direction * distance, min, max);
        _followTargetX = target;
        if (_isGrounded) Top = GroundedTop(workArea);
        SetState(state, 12);
    }

    private void UpdateAnimation(double seconds)
    {
        var frames = _skin.Animations[_state];
        var stateSeconds = Math.Max(0, (_clock.Elapsed - _stateStartedAt).TotalSeconds);
        var isWalking = IsLocomotion(_state);
        var strideLength = GetStrideLength();
        if (isWalking)
        {
            var strideProgress = _walkDistance / strideLength;
            _frameIndex = (int)(strideProgress * frames.Length) % frames.Length;
        }
        else
        {
            var framesPerSecond = _skin.GetFrameRate(_state);
            _frameIndex = _state is PetState.Backflip or PetState.Landing || IsStationaryPlay
                ? Math.Min(frames.Length - 1, (int)(stateSeconds * framesPerSecond))
                : (int)(stateSeconds * framesPerSecond) % frames.Length;
        }
        var nextFrame = frames[_frameIndex];

        if (_state == PetState.Idle)
        {
            var now = DateTime.Now;
            if (_blinkStartedAt is null && now >= _nextBlink)
            {
                _blinkStartedAt = now;
            }
            if (_blinkStartedAt is DateTime blinkStartedAt)
            {
                var blinkIndex = (int)((now - blinkStartedAt).TotalSeconds / _skin.BlinkFrameDurationSeconds);
                if (blinkIndex < _skin.BlinkFrames.Length)
                {
                    nextFrame = _skin.BlinkFrames[blinkIndex];
                }
                else
                {
                    _blinkStartedAt = null;
                    nextFrame = frames[0];
                }
                _nextBlink = now.AddSeconds(_random.NextDouble() * 7 + 8);
            }
        }

        if (!string.Equals(_currentFrame, nextFrame, StringComparison.Ordinal) &&
            !string.Equals(_pendingFrame, nextFrame, StringComparison.Ordinal))
        {
            TransitionToFrame(nextFrame);
        }

        var transitionScaleY = 1.0;
        var transitionScaleX = 1.0;
        var transitionOffsetY = 0.0;
        UpdateFrameTransition(ref transitionScaleX, ref transitionScaleY, ref transitionOffsetY);

        var breathe = isWalking
            ? 1.0
            : _state == PetState.Sleeping
            ? 1 + Math.Sin(seconds * 2.1) * 0.018
            : 1 + Math.Sin(seconds * 3.2) * 0.008;
        var stretchX = _state == PetState.Stretching && !_skin.UseDirectFrameSwap ? 1.035 : 1.0;
        var stretchY = _state == PetState.Stretching && !_skin.UseDirectFrameSwap ? 0.965 : 1.0;
        var isSinging = _state == PetState.Singing;
        var singingSway = isSinging ? Math.Sin(stateSeconds * 4.4) : 0;
        var walkPhase = _walkDistance / strideLength * Math.PI * 2;
        var walkLift = isWalking ? -Math.Abs(Math.Sin(walkPhase)) * (_state == PetState.Playing ? 2.3 : 0.45) : 0;
        var walkCompression = isWalking
            ? 1 - Math.Abs(Math.Sin(walkPhase)) * (_state == PetState.Playing ? 0.009 : 0.002)
            : 1;
        var sizeScale = _frameScales.GetValueOrDefault(nextFrame, 1.0);
        SpriteScale.ScaleX = (_facingRight ? -1 : 1) * sizeScale * stretchX * transitionScaleX;
        SpriteScale.ScaleY = sizeScale * (_state == PetState.Dragged ? 1.035 : breathe) * stretchY * walkCompression *
                             (isSinging ? 1 + Math.Abs(singingSway) * 0.018 : 1) * transitionScaleY;
        SpriteRotate.Angle = isWalking
            ? Math.Clamp(_velocityX / 105.0, -1, 1) * (_facingRight ? -0.5 : 0.5)
            : isSinging ? singingSway * 2.4 : 0;
        SpriteTranslate.X = _state == PetState.Watching
            ? Math.Sin(stateSeconds * 2.2) * 1.4
            : isSinging ? singingSway * 2.2 : 0;
        SpriteTranslate.Y = isWalking
            ? walkLift + transitionOffsetY
            : (_state == PetState.SeekingAttention
                ? -2.5 + Math.Sin(stateSeconds * 4.5) * 1.5
                : isSinging ? -Math.Abs(singingSway) * 2.2 : 0) + transitionOffsetY;
        if (_state == PetState.Backflip)
        {
            var progress = Math.Clamp((stateSeconds - 0.2) / 0.7, 0, 1);
            SpriteScale.ScaleY = 1;
            SpriteRotate.Angle = 0;
            SpriteTranslate.Y = -32 * Math.Sin(progress * Math.PI);
        }
    }

    private bool TryBackflip()
    {
        if (!_isGrounded || _clock.Elapsed < _nextBackflip || BackflipBlockReason() is not null) return false;
        StartBackflip();
        return true;
    }

    private string? BackflipBlockReason()
    {
        if (!_skin.Animations.ContainsKey(PetState.Backflip)) return "当前皮肤还没有后空翻动作，请先换成长毛加菲猫。";
        if (_state == PetState.Backflip) return "正在后空翻，等我落地再来。";
        if (_dragging || _state == PetState.Dragged) return "先把我放下来，再翻跟头。";
        if (_state == PetState.Landing) return "等我落地站稳，再翻跟头。";
        if (_state == PetState.Sleeping) return "我正在睡觉，醒来后再翻跟头。";
        if (_pet.Energy < 20) return "精力不足，休息恢复后才能后空翻。";
        return null;
    }

    private string RequestBackflip()
    {
        var reason = BackflipBlockReason();
        if (reason is not null) return reason;
        if (_clock.Elapsed < _nextManualBackflip) return "刚翻完，稍等两秒再来。";
        StartBackflip();
        return "开始后空翻啦。";
    }

    private void StartBackflip()
    {
        _nextBackflip = _clock.Elapsed + TimeSpan.FromMinutes(2);
        _nextManualBackflip = _clock.Elapsed + TimeSpan.FromSeconds(3.2);
        _followTargetX = null;
        _velocityX = 0;
        SpriteTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        _pendingFrame = null;
        _pet.Energy = Math.Max(0, _pet.Energy - 2);
        SetState(PetState.Backflip, 1.2);
    }

    private void TransitionToFrame(string nextFrame)
    {
        if (string.IsNullOrEmpty(_currentFrame))
        {
            _currentFrame = nextFrame;
            PetImage.Source = _images[nextFrame];
            return;
        }

        if (_skin.UseDirectFrameSwap ||
            _state is PetState.Walking or PetState.Following or PetState.Playing or PetState.Dragged or PetState.Landing)
        {
            PetImage.Source = _images[nextFrame];
            _currentFrame = nextFrame;
            _pendingFrame = null;
            return;
        }

        _pendingFrame = nextFrame;
        _frameTransitionStartedAt = DateTime.Now;
        _frameTransitionSwapped = false;
    }

    private void UpdateFrameTransition(ref double scaleX, ref double scaleY, ref double offsetY)
    {
        if (_pendingFrame is null) return;

        const double swapAt = 0.075;
        const double duration = 0.19;
        var elapsed = (DateTime.Now - _frameTransitionStartedAt).TotalSeconds;
        if (!_frameTransitionSwapped && elapsed >= swapAt)
        {
            PetImage.Source = _images[_pendingFrame];
            _currentFrame = _pendingFrame;
            _frameTransitionSwapped = true;
        }

        if (elapsed >= duration)
        {
            _pendingFrame = null;
            return;
        }

        var progress = Math.Clamp(elapsed / duration, 0, 1);
        var envelope = Math.Sin(progress * Math.PI);
        scaleY = 1 - envelope * 0.035;
        scaleX = 1 + envelope * 0.012;
        offsetY = -envelope * 0.8;
    }

    private void SetState(PetState state, double durationSeconds = 0)
    {
        var previousState = _state;
        SpriteTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        SpriteTranslate.Y = 0;
        _pendingFrame = null;
        if (previousState == PetState.Singing && state != PetState.Singing) _sound.Stop();
        if (previousState == PetState.Sleeping && state != PetState.Sleeping) _sound.StopLooping();
        _state = state;
        _frameIndex = 0;
        if (IsLocomotion(state) && !IsLocomotion(previousState))
        {
            _walkDistance = 0;
        }
        _stateStartedAt = _clock.Elapsed;
        _stateUntil = durationSeconds > 0 ? _stateStartedAt + TimeSpan.FromSeconds(durationSeconds) : TimeSpan.MaxValue;
        PetRuntimeDiagnostics.Record($"state={previousState}->{state} duration={durationSeconds:F2}");
        if (!IsLocomotion(state))
        {
            _followTargetX = null;
            _velocityX = 0;
        }
        if (state == PetState.Idle && previousState != PetState.Idle)
        {
            _nextDecision = DateTime.Now.AddSeconds(_random.NextDouble() * 5 + 4);
            _nextBlink = DateTime.Now.AddSeconds(_random.NextDouble() * 5 + 5);
            _blinkStartedAt = null;
        }
        if (state == PetState.Sleeping && previousState != PetState.Sleeping)
        {
            StartSleepPurr();
        }
    }

    private void StartSleepPurr()
    {
        _sound.PlayLooping(SoundCue.Purr, 0.36);
    }

    private static double MoveTowards(double current, double target, double maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + Math.Sign(target - current) * maxDelta;
    }

    private double GetStrideLength() => _state == PetState.Playing ? 28.0 : 58.0;

    private bool IsStationaryPlay => _state == PetState.Playing && _skin.UseDirectFrameSwap;

    private bool IsLocomotion(PetState state) => state is PetState.Walking or PetState.Following ||
        state == PetState.Playing && !_skin.UseDirectFrameSwap;

    private void StartPlay()
    {
        if (_state is PetState.Playing or PetState.Backflip) return;
        if (_skin.UseDirectFrameSwap)
            SetState(PetState.Playing, 1.6);
        else if (!_settings.MovementEnabled)
            SetState(PetState.Petted, 1.5);
        else
            StartWalk(PetState.Playing, 90, 240);
    }

    private void AttachRendering()
    {
        if (_renderingAttached) return;
        _lastRender = _clock.Elapsed;
        _nextRender = _lastRender;
        CompositionTarget.Rendering += RenderFrame;
        _renderingAttached = true;
    }

    private void DetachRendering()
    {
        if (!_renderingAttached) return;
        CompositionTarget.Rendering -= RenderFrame;
        _renderingAttached = false;
    }

    private void Window_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (IsVisible)
        {
            AttachRendering();
        }
        else
        {
            DetachRendering();
        }
    }

    private void Pet_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _mouseDownScreen = PointToScreen(e.GetPosition(this));
        _windowAtMouseDown = new Point(Left, Top);
        _dragging = false;
        PetVisual.CaptureMouse();
        e.Handled = true;
    }

    private void Pet_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !PetVisual.IsMouseCaptured) return;
        var current = PointToScreen(e.GetPosition(this));
        var delta = DeviceVectorToDip(current - _mouseDownScreen);
        if (!_dragging && delta.Length > 7)
        {
            _dragging = true;
            _isGrounded = false;
            SetState(PetState.Dragged);
            ShowPhrase("轻一点，我很有分量。", 1800);
        }
        if (!_dragging) return;

        Left = _windowAtMouseDown.X + delta.X;
        Top = _windowAtMouseDown.Y + delta.Y;
    }

    private void Pet_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            CompleteDrag();
        }
        else
        {
            if (e.ClickCount >= 2) PlayTogether();
            else Pet();
        }
        PetVisual.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void Pet_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging && !_isExiting) CompleteDrag();
    }

    private void CompleteDrag()
    {
        _dragging = false;
        var workArea = CurrentWorkArea();
        _isGrounded = PetGroundingGeometry.ShouldSnapToGround(
            Top, workArea.Bottom, Height, PetVisual.Height, _groundContactY, 72);
        ClampToVisibleArea();
        SetState(PetState.Landing, _skin.UseDirectFrameSwap ? 0.72 : 0.34);
        if (!_skin.UseDirectFrameSwap) RunLandingBounce();
    }

    private void Pet()
    {
        var now = DateTime.Now;
        _petStreak = now - _lastPetAt <= TimeSpan.FromSeconds(2.2) ? _petStreak + 1 : 1;
        _lastPetAt = now;
        _pet.Mood = Math.Clamp(_pet.Mood + 8, 0, 100);
        RecordInteraction(_petStreak <= 3 ? 1.2 : 0.25);
        SetState(PetState.Petted, 1.5);
        ShowPhrase(_petStreak switch
        {
            3 => "好吧，你赢了。继续。",
            >= 5 => "发型要被你摸乱了。",
            _ => _phrases.OnPet(_profile)
        }, 1800);
        _sound.Play(SoundCue.Purr);
    }

    private void PlayTogether()
    {
        if (_state is PetState.Playing or PetState.Backflip) return;
        _pet.Mood = Math.Clamp(_pet.Mood + 11, 0, 100);
        _pet.Energy = Math.Clamp(_pet.Energy - 2, 0, 100);
        RecordInteraction(1.6);
        StartPlay();
        ShowPhrase(_phrases.ForAction(BehaviorAction.Play, _profile, _pet), 2100);
    }

    private void Feed()
    {
        _pet.Hunger = Math.Clamp(_pet.Hunger - 38, 0, 100);
        _pet.Mood = Math.Clamp(_pet.Mood + 6, 0, 100);
        RecordInteraction(0.8);
        SetState(PetState.Eating, 3.5);
        ShowPhrase(_phrases.OnFeed(_profile), 2300);
        _sound.Play(SoundCue.Feed);
    }

    private void Call()
    {
        if (_state == PetState.Sleeping) SetState(PetState.Idle);
        _sound.Play(SoundCue.Meow);
        GetCursorPos(out var cursor);
        var source = PresentationSource.FromVisual(this);
        var scale = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1;
        var workArea = CurrentWorkArea();
        _followTargetX = Math.Clamp(
            cursor.X * scale - Width / 2,
            workArea.Left,
            Math.Max(workArea.Left, workArea.Right - Width));
        if (_isGrounded) Top = GroundedTop(workArea);
        SetState(PetState.Following, 8);
        RecordInteraction(0.35);
        ShowPhrase(_phrases.OnCall(_profile), 1800);
    }

    private void Sleep()
    {
        SetState(PetState.Sleeping, 90);
        ShowPhrase(_phrases.ForAction(BehaviorAction.Sleep, _profile, _pet), 2200);
    }

    private void Sing()
    {
        _pet.Mood = Math.Clamp(_pet.Mood + 5, 0, 100);
        _pet.Energy = Math.Clamp(_pet.Energy - 1, 0, 100);
        RecordInteraction(0.6);
        SetState(PetState.Singing, 6.6);
        ShowPhrase($"♪ {_phrases.ForAction(BehaviorAction.Sing, _profile, _pet)}", 2600);
        _sound.Play(SoundCue.Song);
    }

    private void RunLandingBounce()
    {
        var animation = new System.Windows.Media.Animation.DoubleAnimation
        {
            From = -16,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(330),
            EasingFunction = new System.Windows.Media.Animation.BounceEase
            {
                Bounces = 2,
                Bounciness = 2,
                EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
            }
        };
        SpriteTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, animation);
    }

    private void RunAttentionNudge()
    {
        var animation = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(720)
        };
        animation.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromPercent(0)));
        animation.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(-7, System.Windows.Media.Animation.KeyTime.FromPercent(0.35)));
        animation.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromPercent(0.7)));
        animation.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(-3, System.Windows.Media.Animation.KeyTime.FromPercent(0.85)));
        animation.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromPercent(1)));
        SpriteTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, animation);
    }

    private void RecordInteraction(double bondGain)
    {
        _pet.InteractionCount++;
        _pet.Bond = Math.Clamp(_pet.Bond + bondGain, 0, 100);
    }

    private void Pet_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        PetVisual.ContextMenu!.IsOpen = true;
        e.Handled = true;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem($"和{_profile.Name}聊天", (_, _) => OpenChat()));
        menu.Items.Add(MenuItem("日常计划", (_, _) => PlanHub.Open()));
        menu.Items.Add(MenuItem("Agent 中心 · 游戏与美照", (_, _) => OpenAgentCenter()));
        menu.Items.Add(MenuItem($"和{_profile.Name}语音说话", (_, _) => OpenVoice()));
        menu.Items.Add(MenuItem($"和{_profile.Name}下五子棋", (_, _) => OpenGomoku()));
        menu.Items.Add(MenuItem("小强的秘密生活 · 故事养成", (_, _) => OpenStory()));
        menu.Items.Add(MenuItem("打开小电视", (_, _) => OpenTv()));
        menu.Items.Add(MenuItem("查看档案", (_, _) => OpenProfile()));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem($"喂{_profile.Name}", (_, _) => Feed()));
        menu.Items.Add(MenuItem("叫它过来", (_, _) => Call()));
        menu.Items.Add(MenuItem("让它睡觉", (_, _) => Sleep()));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("帮我用微信截图", (_, _) => RunDesktopAction(_desktopActions.StartWeChatScreenshot)));
        menu.Items.Add(MenuItem("帮我打开微信窗口", (_, _) => RunDesktopAction(_desktopActions.OpenWeChat)));
        menu.Items.Add(MenuItem("帮我切换音乐", (_, _) => RunDesktopAction(_desktopActions.NextMusic)));
        menu.Items.Add(MenuItem("帮我新建一个文件夹", (_, _) => RunDesktopAction(_desktopActions.CreateDesktopFolder)));
        menu.Items.Add(new Separator());
        menu.Items.Add(BuildSkinMenu());
        if (_skin.Animations.ContainsKey(PetState.Backflip))
            menu.Items.Add(MenuItem("后空翻", (_, _) =>
            {
                ShowPhrase(RequestBackflip(), 2200);
            }));
        menu.Items.Add(MenuItem("设置", (_, _) => OpenSettings()));
        menu.Items.Add(MenuItem(_settings.SoundEnabled ? "静音" : "开启声音", (_, _) => ToggleSound()));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("退出", (_, _) => ShutdownApp()));
        PetVisual.ContextMenu = menu;
    }

    private static MenuItem MenuItem(string header, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = header };
        item.Click += handler;
        return item;
    }

    private MenuItem BuildSkinMenu()
    {
        var menu = new MenuItem { Header = "换肤" };
        foreach (var skin in PetSkinService.All)
        {
            var item = MenuItem(skin.Name, (_, _) => SelectSkin(skin.Id));
            item.IsCheckable = true;
            item.IsChecked = string.Equals(_skin.Id, skin.Id, StringComparison.Ordinal);
            menu.Items.Add(item);
        }
        return menu;
    }

    private ContextMenu BuildTrayMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("显示/隐藏", (_, _) => ToggleVisibility()));
        menu.Items.Add(MenuItem($"和{_profile.Name}聊天", (_, _) => OpenChat()));
        menu.Items.Add(MenuItem("日常计划", (_, _) => PlanHub.Open()));
        menu.Items.Add(MenuItem("Agent 中心 · 游戏与美照", (_, _) => OpenAgentCenter()));
        menu.Items.Add(MenuItem("语音说话", (_, _) => OpenVoice()));
        menu.Items.Add(MenuItem("下五子棋", (_, _) => OpenGomoku()));
        menu.Items.Add(MenuItem("秘密生活 · 故事养成", (_, _) => OpenStory()));
        menu.Items.Add(MenuItem("小电视", (_, _) => OpenTv()));
        menu.Items.Add(MenuItem("查看档案", (_, _) => OpenProfile()));
        menu.Items.Add(MenuItem($"喂{_profile.Name}", (_, _) => Feed()));
        menu.Items.Add(MenuItem("微信截图", (_, _) => RunDesktopAction(_desktopActions.StartWeChatScreenshot)));
        menu.Items.Add(MenuItem("打开微信", (_, _) => RunDesktopAction(_desktopActions.OpenWeChat)));
        menu.Items.Add(MenuItem("切换音乐", (_, _) => RunDesktopAction(_desktopActions.NextMusic)));
        menu.Items.Add(MenuItem("新建文件夹", (_, _) => RunDesktopAction(_desktopActions.CreateDesktopFolder)));
        menu.Items.Add(BuildSkinMenu());
        menu.Items.Add(MenuItem("设置", (_, _) => OpenSettings()));
        var startup = MenuItem("开机启动", (_, _) =>
        {
            _settings.StartWithWindows = !_settings.StartWithWindows;
            StartupService.SetEnabled(_settings.StartWithWindows);
            _trayMenu = BuildTrayMenu();
            Save();
        });
        startup.IsCheckable = true;
        startup.IsChecked = _settings.StartWithWindows;
        menu.Items.Add(startup);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("退出", (_, _) => ShutdownApp()));
        return menu;
    }

    private void RunDesktopAction(Func<DesktopActionResult> action)
    {
        var result = ExecuteDesktopAction(action);
        ShowPhrase(result.Message, result.Succeeded ? 1900 : 2600);
    }

    private DesktopActionResult ExecuteDesktopAction(Func<DesktopActionResult> action)
    {
        var result = action();
        if (result.Succeeded)
        {
            RecordInteraction(0.2);
            _sound.Play(SoundCue.Meow);
        }
        return result;
    }

    private void ToggleSound()
    {
        _settings.SoundEnabled = !_settings.SoundEnabled;
        if (_settings.SoundEnabled)
        {
            if (_state == PetState.Sleeping) StartSleepPurr();
            else _sound.Play(SoundCue.Preview);
        }
        else _sound.Stop();
        BuildContextMenu();
        ShowPhrase(_settings.SoundEnabled ? "声音回来了。" : "安静模式。", 1600);
        Save();
    }

    private async void SelectSkin(string skinId)
    {
        if (!await SwitchSkinAsync(skinId)) return;
        _agentCenterWindow?.Close();
        _agentCenterWindow = null;
        BuildContextMenu();
        _trayMenu = BuildTrayMenu();
        ShowPhrase($"换成{_skin.Name}了。", 1800);
        Save();
    }

    private async Task<bool> SwitchSkinAsync(string skinId)
    {
        var nextSkin = PetSkinService.Get(skinId);
        _skinLoadCancellation?.Cancel();
        if (string.Equals(_skin.Id, nextSkin.Id, StringComparison.Ordinal))
        {
            _settings.SkinId = _skin.Id;
            return false;
        }
        using var cancellation = new CancellationTokenSource();
        _skinLoadCancellation = cancellation;
        PetSpriteSet sprites;
        try
        {
            sprites = await Task.Run(() => PetSpriteLoader.Load(nextSkin, cancellation.Token), cancellation.Token);
            if (cancellation.IsCancellationRequested || _isExiting) return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception exception)
        {
            PetRuntimeDiagnostics.Record($"skin-load-failed={exception.GetType().Name}");
            _settings.SkinId = _skin.Id;
            ShowPhrase("这套皮肤暂时没加载好，请稍后再试。", 2200);
            return false;
        }
        finally
        {
            if (ReferenceEquals(_skinLoadCancellation, cancellation)) _skinLoadCancellation = null;
        }
        _skin = nextSkin;
        _settings.SkinId = nextSkin.Id;
        ApplySprites(sprites);
        _currentFrame = string.Empty;
        _pendingFrame = null;
        _blinkStartedAt = null;
        ClampToVisibleArea();
        SetState(PetState.Idle);
        return true;
    }

    private async void OpenSettings()
    {
        var dialog = new SettingsWindow(_settings, _profile, _behavior);
        if (AuxiliaryWindowPolicy.ShowDialog(this, dialog) != true) return;
        _settings = dialog.ResultSettings;
        _profile = dialog.ResultProfile;
        _behavior = dialog.ResultBehavior;
        await SwitchSkinAsync(_settings.SkinId);
        if (_isExiting) return;
        Topmost = _settings.AlwaysOnTop;
        if (_state == PetState.Sleeping)
        {
            if (_settings.SoundEnabled) StartSleepPurr();
            else _sound.StopLooping();
        }
        if (_chatWindow is not null)
        {
            _chatWindow.CloseForExit();
            _chatWindow = null;
        }
        if (_voiceWindow is not null)
        {
            _voiceWindow.CloseForExit();
            _voiceWindow = null;
        }
        _agentCenterWindow?.Close();
        _agentCenterWindow = null;
        StartupService.SetEnabled(_settings.StartWithWindows);
        BuildContextMenu();
        _trayMenu = BuildTrayMenu();
        Save();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
    }

    private void OpenProfile()
    {
        var dialog = new PetProfileWindow(_profile, _pet);
        AuxiliaryWindowPolicy.ShowDialog(this, dialog);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
    }

    private void OpenChat()
    {
        if (!_settings.AiChatEnabled)
        {
            ShowPhrase("聊天功能在设置里睡着了。", 2200);
            OpenSettings();
            return;
        }

        if (_chatWindow is null)
        {
            _chatWindow = AuxiliaryWindowPolicy.Configure(new ChatWindow(_credentials, _profile, _settings.SkinId, ShowChatReply, BuildVoiceCommands(), OpenAgentCenter));
            _chatWindow.Closed += (_, _) => _chatWindow = null;
            _chatWindow.BringForward();
        }
        else
        {
            _chatWindow.Topmost = false;
            _chatWindow.BringForward();
        }
    }

    private void OpenVoice()
    {
        if (!_settings.VoiceEnabled)
        {
            ShowPhrase("语音功能在设置里关着。", 2200);
            OpenSettings();
            return;
        }

        if (_voiceWindow is null)
        {
            _voiceWindow = AuxiliaryWindowPolicy.Configure(new VoiceWindow(
                _profile.Name,
                HandleVoiceTextAsync,
                () => _settings.VoiceSpeakEnabled,
                _credentials,
                () => _settings,
                () => BuildVoiceCommands().SelectMany(command => command.Keywords).Distinct().ToList()));
            _voiceWindow.Closed += (_, _) => _voiceWindow = null;
            _voiceWindow.Show();
            ShowPhrase("我在听。别太大声。", 1800);
        }
        else
        {
            _voiceWindow.Topmost = false;
            _voiceWindow.BringForward();
        }
    }

    private void OpenGomoku()
    {
        if (_gomokuWindow is null)
        {
            _gomokuWindow = AuxiliaryWindowPolicy.Configure(new GomokuWindow(_profile.Name));
            _gomokuWindow.Closed += (_, _) => _gomokuWindow = null;
            _gomokuWindow.Show();
            ShowPhrase("来，摆棋盘。", 1800);
        }
        else
        {
            _gomokuWindow.Topmost = false;
            _gomokuWindow.Activate();
        }
    }

    private void OpenTv()
    {
        TvProgramLibrary.EnsureLibraryReady();
        if (_tvWindow is null)
        {
            _tvWindow = AuxiliaryWindowPolicy.Configure(new TvWindow(_profile.Name));
            _tvWindow.Closed += (_, _) => _tvWindow = null;
            _tvWindow.Show();
            ShowPhrase("电视打开了。节目要自己放进节目夹。", 2400);
        }
        else
        {
            _tvWindow.Topmost = false;
            _tvWindow.BringForward();
        }
    }

    private void ShowChatReply(string reply)
    {
        RecordInteraction(0.25);
        var compact = string.Join(" ", reply.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        if (compact.Length > 44) compact = compact[..44] + "…";
        ShowPhrase(compact, Math.Clamp(1800 + compact.Length * 55, 2200, 4800));
    }

    private async Task<VoiceTurnResult> HandleVoiceTextAsync(string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var commands = BuildVoiceCommands();
        var match = _voiceRouter.Match(text, commands);
        if (match is not null)
        {
            var message = await match.Command.ExecuteAsync();
            ShowPhrase(message, 2300);
            return new VoiceTurnResult(message, CommandExecuted: true);
        }

        VoiceLog.Write($"未匹配到指令，改走对话。长度={text.Trim().Length}");
        var reply = await AskDeepSeekFromVoiceAsync(text, cancellationToken);
        ShowChatReply(reply);
        return new VoiceTurnResult(reply, CommandExecuted: false);
    }

    private IReadOnlyList<PetVoiceCommand> BuildVoiceCommands() =>
    [
        new("后空翻", ["后空翻", "翻个跟头", "翻个后空翻", "表演后空翻", "翻一个跟头"],
            () => Task.FromResult(RequestBackflip()), RequiresExactIntent: true),
        new("微信截图", ["微信截图", "帮我截图", "截图", "截个图", "微信截屏", "截屏"], () =>
        {
            var result = ExecuteDesktopAction(_desktopActions.StartWeChatScreenshot);
            return Task.FromResult(result.Message);
        }),
        new("打开微信", ["打开微信", "微信窗口", "帮我打开微信", "切到微信", "显示微信"], () =>
        {
            var result = ExecuteDesktopAction(_desktopActions.OpenWeChat);
            return Task.FromResult(result.Message);
        }),
        new("切换音乐", ["切换音乐", "下一首", "切歌", "换首歌", "换歌"], () =>
        {
            var result = ExecuteDesktopAction(_desktopActions.NextMusic);
            return Task.FromResult(result.Message);
        }),
        new("新建文件夹", ["新建文件夹", "建文件夹", "创建文件夹", "桌面新建文件夹"], () =>
        {
            var result = ExecuteDesktopAction(_desktopActions.CreateDesktopFolder);
            return Task.FromResult(result.Message);
        }),
        new("下五子棋", ["下五子棋", "打开五子棋", "来盘五子棋", "玩五子棋", "五子棋"], () =>
        {
            OpenGomoku();
            return Task.FromResult("棋盘摆好了。");
        }),
        new("小电视", ["打开电视", "看电视", "小电视", "打开小电视", "看小品", "开电视", "看会儿电视", "放电视", "电视打开", "来看小电视"], () =>
        {
            OpenTv();
            return Task.FromResult("电视打开了。");
        }),
        new("换台", ["换台", "换节目", "下一个节目", "下一台", "换个节目"], () =>
        {
            if (_tvWindow is null) OpenTv();
            else _tvWindow.NextProgram();
            return Task.FromResult("换台了。");
        }),
        new("聊天", ["聊天", "打开聊天", "和你聊天", "文字聊天"], () =>
        {
            OpenChat();
            return Task.FromResult("聊天窗口打开了。");
        }),
        new("Agent中心", ["Agent中心", "打开Agent中心", "智能体中心", "生成美照", "宠物美照", "图片创作", "查看游戏状态", "游戏助手"], () =>
        {
            OpenAgentCenter();
            return Task.FromResult("Agent 中心打开了，可以查看游戏状态或生成宠物美照。");
        }),
        new("设置", ["打开设置", "设置", "小强设置", "调整设置"], () =>
        {
            OpenSettings();
            return Task.FromResult("设置打开了。");
        }),
        new("喂食", ["喂小强", "喂一下", "吃饭", "吃东西", "给你吃", "喂食", "喂它", "喂你", "吃点东西", "饿了喂一下", "给小强吃饭"], () =>
        {
            Feed();
            return Task.FromResult("吃到了。");
        }),
        new("呼唤", ["过来", "叫过来", "来我这里", "跟我来", "小强过来", "过来一下", "到我这儿来", "到我这里来", "过来这边", "快过来"], () =>
        {
            Call();
            return Task.FromResult("来了。大概。");
        }),
        new("睡觉", ["睡觉", "去睡觉", "休息一下", "让你睡觉"], () =>
        {
            Sleep();
            return Task.FromResult("那我睡一会儿。");
        }),
        new("静音", ["静音", "安静", "别出声", "关闭声音"], () =>
        {
            if (_settings.SoundEnabled) ToggleSound();
            return Task.FromResult("安静模式。");
        }),
        new("开启声音", ["开启声音", "打开声音", "恢复声音", "出声"], () =>
        {
            if (!_settings.SoundEnabled) ToggleSound();
            return Task.FromResult("声音回来了。");
        })
    ];

    private async Task<string> AskDeepSeekFromVoiceAsync(string text, CancellationToken cancellationToken)
    {
        if (!_settings.AiChatEnabled)
        {
            return "这个不像功能指令。聊天功能现在关着。";
        }

        string? key;
        try
        {
            key = _credentials.ReadApiKey();
        }
        catch
        {
            return "API Key 暂时读不到。";
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            return "先在设置里填好 DeepSeek API Key。";
        }

        try
        {
            var messages = new[] { new ChatMessage("user", text) };
            var builder = new System.Text.StringBuilder();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await foreach (var chunk in _voiceDeepSeek.StreamReplyAsync(key, _profile, messages, timeout.Token))
            {
                builder.Append(chunk);
            }
            var reply = builder.ToString().Trim();
            return reply.Length > 0 ? reply : "我想了一下，但没想出声音。";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show();
            Activate();
        }
    }

    private void ShowPhrase(string text, int milliseconds)
    {
        SpeechText.Text = text;
        SpeechBubble.Visibility = Visibility.Visible;
        _bubbleUntil = DateTime.Now.AddMilliseconds(milliseconds);
    }

    private void LoadImages()
    {
        ApplySprites(PetSpriteLoader.Load(_skin));
    }

    private void ApplySprites(PetSpriteSet sprites)
    {
        _images = sprites.Images;
        _alphaMasks = sprites.AlphaMasks;
        _groundContactY = sprites.GroundContactY;
        _frameScales = sprites.FrameScales;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WindowMessageHook);
            AddTrayIcon(source.Handle);
        }
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmNcHitTest = 0x0084;
        const int HtTransparent = -1;
        if (message == WmTrayIcon)
        {
            HandleTrayMessage(lParam);
            handled = true;
            return IntPtr.Zero;
        }
        if (message != WmNcHitTest || _dragging) return IntPtr.Zero;

        var packed = lParam.ToInt64();
        var screenPoint = new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff));
        var local = ((UIElement)Content).PointFromScreen(screenPoint);
        if (IsPetPixelHit(local)) return IntPtr.Zero;

        handled = true;
        return new IntPtr(HtTransparent);
    }

    private bool IsPetPixelHit(Point contentPoint)
    {
        if (PetImage.ActualWidth <= 0 || PetImage.ActualHeight <= 0) return false;
        var local = ((UIElement)Content).TranslatePoint(contentPoint, PetImage);
        var x = (int)Math.Floor(local.X * 256 / PetImage.ActualWidth);
        var y = (int)Math.Floor(local.Y * 256 / PetImage.ActualHeight);
        return x is >= 0 and < 256 && y is >= 0 and < 256 &&
               _alphaMasks.TryGetValue(_currentFrame, out var alpha) && alpha[y * 256 + x] >= 24;
    }

    private void AddTrayIcon(IntPtr windowHandle)
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)) return;

        ExtractIconEx(executable, 0, out var largeIcon, out var smallIcon, 1);
        _trayIconHandle = smallIcon != IntPtr.Zero ? smallIcon : largeIcon;
        if (smallIcon != IntPtr.Zero && largeIcon != IntPtr.Zero) DestroyIcon(largeIcon);
        if (_trayIconHandle == IntPtr.Zero) return;

        var data = CreateTrayData(windowHandle);
        if (!ShellNotifyIcon(0, ref data)) return;
        _trayIconAdded = true;
        data.TimeoutOrVersion = 4;
        ShellNotifyIcon(4, ref data);
    }

    private NotifyIconData CreateTrayData(IntPtr windowHandle) => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(),
        WindowHandle = windowHandle,
        Id = 1,
        Flags = 0x01 | 0x02 | 0x04,
        CallbackMessage = WmTrayIcon,
        IconHandle = _trayIconHandle,
        Tip = "小强桌面宠物",
        Info = string.Empty,
        InfoTitle = string.Empty
    };

    private void HandleTrayMessage(IntPtr lParam)
    {
        const int WmContextMenu = 0x007B;
        const int WmLeftButtonDoubleClick = 0x0203;
        const int WmRightButtonUp = 0x0205;
        var notification = (int)(lParam.ToInt64() & 0xffff);

        if (notification == 0x0405)
        {
            PlanHub.Open();
        }
        else if (notification == WmLeftButtonDoubleClick)
        {
            ToggleVisibility();
        }
        else if (notification is WmContextMenu or WmRightButtonUp)
        {
            _trayMenu.Placement = PlacementMode.MousePoint;
            _trayMenu.IsOpen = true;
        }
    }

    private void RemoveTrayIcon()
    {
        if (_trayIconAdded)
        {
            var windowHandle = new WindowInteropHelper(this).Handle;
            var data = CreateTrayData(windowHandle);
            ShellNotifyIcon(2, ref data);
            _trayIconAdded = false;
        }
        if (_trayIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
        }
    }

    private Vector DeviceVectorToDip(Vector vector)
    {
        var source = PresentationSource.FromVisual(this);
        return source?.CompositionTarget?.TransformFromDevice.Transform(vector) ?? vector;
    }

    private void RestorePosition()
    {
        Left = _pet.Left ?? (SystemParameters.WorkArea.Right - Width - 28);
        Top = _pet.Top ?? SystemParameters.WorkArea.Top;
        var workArea = CurrentWorkArea();
        _isGrounded = _pet.Top is null || PetGroundingGeometry.ShouldSnapToGround(
            Top, workArea.Bottom, Height, PetVisual.Height, _groundContactY, 72);
        if (_isGrounded) Top = GroundedTop(workArea);
        ClampToVisibleArea();
    }

    private void ClampToVisibleArea()
    {
        var workArea = CurrentWorkArea();
        var maxX = Math.Max(workArea.Left, workArea.Right - Width);
        Left = Math.Clamp(Left, workArea.Left, maxX);

        workArea = CurrentWorkArea();
        var groundedTop = GroundedTop(workArea);
        if (_isGrounded)
        {
            Top = groundedTop;
            return;
        }
        Top = Math.Clamp(Top, workArea.Top - 48, Math.Max(workArea.Top - 48, groundedTop));
    }

    private Rect CurrentWorkArea()
    {
        var left = double.IsFinite(Left) ? Left : SystemParameters.WorkArea.Left;
        var top = double.IsFinite(Top) ? Top : SystemParameters.WorkArea.Top;
        return _desktopWorkAreas.GetNearest(this, new Rect(left, top, Width, Height));
    }

    private double GroundedTop(Rect workArea) => PetGroundingGeometry.CalculateGroundedTop(
        workArea.Bottom, Height, PetVisual.Height, _groundContactY);

    private void Save()
    {
        if (double.IsFinite(Left)) _pet.Left = Left;
        if (double.IsFinite(Top)) _pet.Top = Top;
        _pet.LastSeenAt = DateTime.Now;
        _saveTask = _settingsService.SaveAsync(_settings, _pet, _profile, _behavior);
    }

    private void UpdateCompanionRecord()
    {
        var today = DateTime.Today;
        if (_pet.LastCompanionDate is null)
        {
            _pet.LastCompanionDate = today;
            _pet.CompanionDays = Math.Max(1, _pet.CompanionDays);
            return;
        }
        if (_pet.LastCompanionDate.Value.Date == today) return;
        _pet.CompanionDays++;
        _pet.LastCompanionDate = today;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isExiting) return;
        e.Cancel = true;
        Hide();
    }

    private async void ShutdownApp()
    {
        if (_isExiting) return;
        _isExiting = true;
        _skinLoadCancellation?.Cancel();
        _timer.Stop();
        DetachRendering();
        _chatWindow?.CloseForExit();
        _voiceWindow?.CloseForExit();
        _gomokuWindow?.Close();
        _tvWindow?.CloseForExit();
        _agentCenterWindow?.Close();
        _sound.Dispose();
        Save();
        try { await _saveTask.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { PetRuntimeDiagnostics.Record("exit-save-timeout"); }
        RemoveTrayIcon();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int iconIndex, out IntPtr largeIcon, out IntPtr smallIcon, uint iconCount);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public IntPtr WindowHandle;
        public uint Id;
        public uint Flags;
        public int CallbackMessage;
        public IntPtr IconHandle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid ItemGuid;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
