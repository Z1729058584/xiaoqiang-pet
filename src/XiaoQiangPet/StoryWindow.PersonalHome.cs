using System.Windows;
using System.Windows.Controls;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private readonly CancellationTokenSource _homeReactionAudio = new();
    private int _personalHomeSpot = -1;
    private HomeCareAction? _personalCareAction;
    private bool IsPersonalHome => _sceneMode && _sceneRoom == 0 && _cozyStory == 0 &&
        _classicPlace < 0 && !_game.IsAway && !_game.ShopActive && !_game.BellActive && !_game.VisitActive;

    private string PersonalHomeHint => _routine.Busy
        ? _routine.Activity == HomeActivity.Bed ? "靠近一点，睡前还想让你摸摸头。"
        : _routine.Activity == HomeActivity.Window ? "风从窗外经过。今天也一起坐一会儿。" : "等我走近，我们一起看看。"
        : _game.RainCompleted ? "纸条已经晾干了。那晚留下的灯，今天也为你亮着。"
        : _game.Data.Rain.Started ? "那晚的故事还没讲完，纸条留在桌上。"
        : "你回来了。窗边、桌旁和沙发边，都留着我们的位置。";

    private void RefreshPersonalHome()
    {
        SceneBackdrop.Source = _cozyDayArt;
        SceneLocation.Text = _profile.Name + "的家 · 私密小家";
        ScenePause.IsEnabled = false;
        ScenePause.Content = "已在家";
        RefreshWellbeing();
        ShowPersonalKeepsakes();
        UpdateSceneDialogue();
        RefreshPersonalHomeHotspots();
    }

    private void RefreshWellbeing()
    {
        HomeWellbeingPanel.Visibility = IsPersonalHome ? Visibility.Visible : Visibility.Collapsed;
        if (!IsPersonalHome) return;
        var state = _game.Data.Wellbeing;
        HungerLabel.Text = $"饥饿 {state.Hunger}%";
        HappinessLabel.Text = $"开心 {state.Happiness}%";
        SleepinessLabel.Text = $"缺觉 {state.Sleepiness}%";
        HungerMeter.Value = state.Hunger;
        HappinessMeter.Value = state.Happiness;
        SleepinessMeter.Value = state.Sleepiness;
    }

    private void TickPersonalReaction()
    {
        if (!IsPersonalHome || !IsVisible || WindowState == WindowState.Minimized ||
            _libraryOpen || _dialogue.IsOpen || _routine.Busy || DateTime.Now <= _poseUntil) return;
        var now = DateTimeOffset.UtcNow;
        var reaction = StoryGame.ChooseHomeReaction(_game.Data.Wellbeing, now);
        PerformPersonalReaction(reaction, now);
    }

    private void PerformPersonalReaction(HomeReaction reaction, DateTimeOffset now)
    {
        if (reaction == HomeReaction.None || !Act(() => _game.RecordHomeReaction(reaction, now))) return;
        _pose = reaction == HomeReaction.Song ? PetState.Singing : PetState.SeekingAttention;
        _poseUntil = DateTime.Now.AddSeconds(reaction == HomeReaction.Song ? 6.6 : 2.6);
        SpeakBriefly(reaction switch {
            HomeReaction.Song => "♪ 今天开心，唱给你听。",
            HomeReaction.HungryMeow => "喵，我有点饿了。",
            _ => "喵，你在忙吗？我想你了。"
        });
        var cue = reaction == HomeReaction.Song ? SoundCue.Song : SoundCue.Meow;
        var token = _homeReactionAudio.Token;
        _ = Task.Run(() => {
            if (!token.IsCancellationRequested) _sound?.Play(cue);
        }, token);
    }

    private void BeginPersonalCare(HomeCareAction action)
    {
        if (!IsPersonalHome || _routine.Busy || _dialogue.IsOpen) return;
        if (!Act(() => _game.RecordHomeAttention(DateTimeOffset.UtcNow))) return;
        _personalCareAction = action;
        _poseUntil = DateTime.MinValue;
        _routine.Request(HomeActivity.CozyInteraction, true,
            action == HomeCareAction.Play ? 300 : 590);
        _nextWander = _clock.Elapsed.TotalSeconds + 45;
        SpeakBriefly(action == HomeCareAction.Play ? "来玩一会儿，抓得住我吗？" :
            action == HomeCareAction.Groom ? "先把毛梳顺。" : "伸个懒腰，再陪你一会儿。");
        UpdateSceneDialogue(); RefreshPersonalHomeHotspots();
    }

    private bool CompletePersonalCare(HomeVisit visit)
    {
        if (_personalCareAction is not { } action || visit.Activity != HomeActivity.CozyInteraction) return false;
        _personalCareAction = null;
        if (!IsPersonalHome) return true;
        if (!Act(() => _game.CareAtHome(action, DateTimeOffset.UtcNow))) return true;
        _pose = action switch {
            HomeCareAction.Play => PetState.Playing,
            HomeCareAction.Groom => PetState.Grooming,
            _ => PetState.Stretching
        };
        _poseUntil = DateTime.Now.AddSeconds(action == HomeCareAction.Play ? 2.5 : 1.8);
        SayInScene(_profile.Name, action switch {
            HomeCareAction.Play => "跑了两圈，心里也跟着亮起来了。",
            HomeCareAction.Groom => "好了，毛顺了。你看，我其实很喜欢被你照顾。",
            _ => "舒展开了。再坐一会儿也好。"
        });
        RefreshWellbeing();
        return true;
    }

    private void ShowPersonalKeepsakes()
    {
        SceneEffects.Children.Clear();
        for (var i = 0; i < 3; i++)
        {
            var gift = _game.Data.Placements[i];
            if (string.IsNullOrEmpty(gift)) continue;
            var art = CreateGift(gift, 48);
            Canvas.SetLeft(art, new double[] { 220, 860, 700 }[i]);
            Canvas.SetTop(art, new double[] { 166, 210, 285 }[i]);
            SceneEffects.Children.Add(art);
        }
    }

    private void RefreshPersonalHomeHotspots()
    {
        SceneHotspots.Children.Clear();
        var available = !_dialogue.IsOpen && !_routine.Busy && _routine.Completed.Count == 0;
        void Spot(string name, Rect bounds, Action run)
        {
            var button = new Button { Width = bounds.Width, Height = bounds.Height,
                Style = (Style)FindResource("HotspotStyle"), IsEnabled = available, ToolTip = name };
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            ConfigureSceneHint(button, name);
            button.Click += (_, _) => run();
            Canvas.SetLeft(button, bounds.X); Canvas.SetTop(button, bounds.Y);
            SceneHotspots.Children.Add(button);
        }
        Spot("窗边 · 陪伴与雨夜", new(62, 25, 255, 204), () => ApproachPersonalHome(0));
        Spot("桌面 · 纸条与回忆", new(800, 221, 140, 139), () => ApproachPersonalHome(1));
        Spot("休息角 · 睡前陪伴", new(454, 182, 336, 175), () => ApproachPersonalHome(2));
        Spot("书架 · 收藏与布置", new(494, 63, 243, 78), () => OpenLibrary(1));
        Spot("家门 · 小巷地图", new(950, 36, 99, 320), OpenWorldMap);
    }

    private void ApproachPersonalHome(int spot)
    {
        if (!IsPersonalHome || _libraryOpen || _routine.Busy || _dialogue.IsOpen || spot is < 0 or > 2) return;
        if (!Act(() => _game.RecordHomeAttention(DateTimeOffset.UtcNow))) return;
        _personalHomeSpot = spot;
        _routine.Request(HomeActivity.CozyInteraction, true, new double[] { 90, 765, 540 }[spot]);
        _poseUntil = DateTime.MinValue;
        _nextWander = _clock.Elapsed.TotalSeconds + 45;
        SpeakBriefly(spot == 0 ? "我来啦。窗边给你留了位置。" : spot == 1 ? "一起看看桌上留下了什么。" : "陪我到沙发边坐坐吧。");
        UpdateSceneDialogue(); RefreshPersonalHomeHotspots();
    }

    private bool CompletePersonalHome(HomeVisit visit)
    {
        if (_personalHomeSpot < 0 || visit.Activity != HomeActivity.CozyInteraction) return false;
        var spot = _personalHomeSpot;
        _personalHomeSpot = -1;
        if (!IsPersonalHome) return true;
        if (spot == 0)
            SayInScene(_profile.Name, _game.RainCompleted
                ? "那晚你留着灯，我就知道这里有人等我。现在天晴了，这个位置还是想留给你。"
                : "今天的风很轻。你想陪我看一会儿，还是听听那晚的雨？",
                ("一起看窗外", () => BeginPersonalRoutine(HomeActivity.Window, 90)),
                (_game.RainCompleted ? "再去雨夜的小窝" : _game.Data.Rain.Started ? "继续那晚的故事" : "你给我留的灯", () => StartCozy(2)),
                ("先坐一会儿", () => { }));
        else if (spot == 1)
            SayInScene("桌上的纸条", _game.RainCompleted
                ? StoryGame.RainEnding(_game.Data.Rain.Choice ?? RainChoice.Care)
                : _game.Data.Rain.Started ? "纸条还留在这里。上次没有读完的那段，我们可以接着看。"
                : "这里留着我们带回家的小东西。以后每一段故事，都有地方安放。",
                ("翻开相册", () => OpenLibrary(2)), ("布置纪念物", () => OpenLibrary(1)),
                (_game.RainCompleted ? "回味那晚" : "看看雨夜故事", () => StartCozy(2)));
        else
            SayInScene(_profile.Name, "在外面总想显得勇敢一点。回到你身边，就可以放心睡了。",
                ("陪你休息", () => BeginPersonalRoutine(HomeActivity.Bed, 540)),
                ("看看我们的习惯", () => OpenLibrary(4)), ("摸摸头", () => HomeSceneCare(false)));
        return true;
    }

    private void BeginPersonalRoutine(HomeActivity activity, double target)
    {
        if (!IsPersonalHome || _routine.Busy) return;
        RequestHome(activity, true, target);
        UpdateSceneDialogue(); RefreshPersonalHomeHotspots();
    }

    private bool PetPersonalBed()
    {
        if (!IsPersonalHome || _routine.Activity != HomeActivity.Bed ||
            _routine.Phase is not (HomePhase.Entering or HomePhase.Staying)) return false;
        _routine.PetBeforeSleep();
        if (Act(() => _game.CareAtHome(HomeCareAction.Pet, DateTimeOffset.UtcNow))) RefreshWellbeing();
        _sound?.Play(SoundCue.Purr);
        SpeakBriefly("嗯，就这样。今晚也会睡得很安心。");
        return true;
    }
}
