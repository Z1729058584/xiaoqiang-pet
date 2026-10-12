using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private int _cozyStory; // 1: bell, 2: rainy evening.
    private bool _cozyReplay, _cozyLamp;
    private BellSearchSave _cozyBellReplay = new();
    private string? _cozyAction;
    private BitmapImage? _cozyDayArt, _cozyRainArt, _cozyUnlitArt;
    private Point? _boxDragStart;
    private bool _cozyLiving;
    private bool _cozyReplayRequested;
    private BellSearchSave CozyBell => _cozyReplay ? _cozyBellReplay : _game.Data.BellSearch;
    private int CozyRainStep => _cozyLiving ? 3 : RainSceneData.Step;

    private void InitializeCozy()
    {
        _cozyDayArt = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/cozy-day-v11.png")); _cozyDayArt.Freeze();
        _cozyRainArt = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/cozy-rain-v11.png")); _cozyRainArt.Freeze();
        _cozyUnlitArt = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/cozy-unlit-v11.png")); _cozyUnlitArt.Freeze();
        InitializeRainScene();
    }
    private void CozyMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogue.IsOpen || _routine.Busy) { SpeakBriefly("先听完这一句，等我停下来。 "); return; }
        SayInScene("小窝里的故事", "归家铃铛、门外的雨声，都是留在这个家的小事。",
            (_game.Data.BellSearch.Completed ? "重温找铃铛" : _game.BellUnfinished ? "继续找铃铛" : "铃铛去哪了", () => StartCozy(1)),
            (_game.RainCompleted ? "重温雨夜" : "你给我留的灯", () => StartCozy(2)), ("继续眼前的事", () => { }));
    }
    private void StartCozy(int story)
    {
        if (story is not (1 or 2)) return;
        if (_game.IsAway || _game.VisitActive || story == 2 && _game.BellActive || _routine.Busy) {
            SayInScene(_profile.Name, "先完成或暂停眼前的探索，再回小窝坐坐。 "); return;
        }
        if (story == 1 && !_game.Data.BellSearch.Completed && !_game.BellUnfinished && !_game.CanStartBell) {
            SayInScene("归家铃铛", "先完成《老板没来开门的那天》，把归家铃铛带回家，就能一起找它了。 "); return;
        }
        if (story == 2 && !_game.Data.Rain.Started && !_game.CanStartRain) {
            SayInScene("雨夜", "先在巷口鱼店完成一段故事。老板认识你们之后，会托小强带回一张纸条。 "); return;
        }
        if (story == 1 && !_game.Data.BellSearch.Completed) {
            if (!Act(() => { if (_game.BellUnfinished) _game.ResumeBellSearch(); else _game.StartBellSearch(); }) || !_game.BellActive) return;
        }
        if (story == 2 && !_game.Data.Rain.Started && !Act(_game.StartRain)) return;
        if (story == 2 && !_game.RainCompleted && !Act(_game.PrepareRainScene)) return;
        if (_libraryOpen) CloseLibrary();
        if (!_sceneMode) { Stage.Children.Remove(PetActor); SceneActors.Children.Add(PetActor); Canvas.SetTop(PetActor, 260); }
        _sceneMode = true; _cozyStory = story; _classicPlace = _classicReplay = _classicApproach = -1;
        _cozyReplay = story == 1 ? _game.Data.BellSearch.Completed : _game.RainCompleted;
        _cozyLiving = _cozyReplay && !_cozyReplayRequested;
        _cozyReplayRequested = false;
        _cozyBellReplay = new() { Started = true };
        if (_cozyLiving) {
            _cozyBellReplay = new() { Started = true, Found = true, Completed = true, HungAt = _game.Data.BellSearch.HungAt };
        }
        _cozyLamp = _game.Data.Room.Light == RoomLight.Night;
        ResetRainScene();
        _cozyAction = null; _routine.Clear(); _routine.Completed.Clear(); _pendingCare = null;
        _fish = false; _sceneRoom = 0; _sceneRevisit = -1; _returnHomeAt = 0;
        _x = _target = story == 2 ? CozyRainStep == 0 ? 875 : 720 : 180; _speed = 0;
        LegacyShell.Visibility = Visibility.Collapsed; SceneShell.Visibility = Visibility.Visible;
        SceneBagPanel.Visibility = Visibility.Collapsed; _dialogue.Clear();
        RefreshScene();
        if (_cozyLiving) { SpeakBriefly("回来了。今天也陪你在这里坐坐。 "); return; }
        if (story == 2) { SpeakBriefly(RainSceneIntroduction); return; }
        SayInScene(_profile.Name, story == 1 ? "铃铛不见了。窗台、纸箱和沙发边，都一起看看吧。" : "雨落下来了。你留着灯，我就知道这里有人等我。", ("一起看看", () => { if (story == 1 && CozyBell.Found) OfferCozyHang(); else if (story == 2 && CozyRainStep == 2) ShowCozyRainPage(); }));
    }
    private string CozyHint => _cozyAction == "rainEnter" ? "门开了。它护着纸条，慢慢走进屋。" :
        _cozyAction == "rainCare" ? "它向毛巾走近，把头轻轻低下来。" :
        _cozyAction == "rainLetter" ? "它把纸条留在桌边，等你一起读。" :
        _cozyAction == "rainCompany" ? "一起走到窗边。今晚不用赶路。" :
        _cozyAction == "rainRest" ? "它找了个舒服的位置，准备在你身边睡一会儿。" :
        _cozyAction != null ? "等它走近，停稳后再一起看看。" : _cozyStory == 1 ?
        CozyBell.Completed ? "铃铛挂好了，轻轻碰一下，就知道我们都在。" : CozyBell.Found ? "给铃铛选一个位置，让声音留在家里。" : CozyBell.Revealed ? "沙发脚边露出金色的铃铛，可以拾起来了。" : "窗台、纸箱、靠垫下，线索还藏在小窝里。" :
        RainSceneHint;

    private void RefreshCozy()
    {
        SceneBackdrop.Source = _cozyStory == 2 ? _cozyLamp ? _cozyRainArt : _cozyUnlitArt : _cozyDayArt;
        SceneLocation.Text = (_cozyStory == 1 ? StoryGame.BellMemoryTitle : StoryGame.RainTitle) + (_cozyLiving ? " · 日常" : _cozyReplay ? " · 重温" : "");
        ScenePause.Content = "回到小窝"; ScenePause.IsEnabled = !_routine.Busy;
        UpdateSceneDialogue(); RefreshCozyHotspots();
        RefreshRainSceneVisuals();
    }
    private void RefreshCozyHotspots()
    {
        ScenePause.IsEnabled = !_routine.Busy;
        SceneHotspots.Children.Clear(); SceneEffects.Children.Clear();
        var available = !_dialogue.IsOpen && !_routine.Busy && !RainAnimating && _cozyAction == null && _routine.Completed.Count == 0;
        void Spot(string label, Rect area, Action action, bool done = false)
        {
            var button = new Button { Width = area.Width, Height = area.Height, Margin = new Thickness(0),
                Style = (Style)FindResource("HotspotStyle"), ToolTip = label, IsEnabled = available };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            Canvas.SetLeft(button, area.X); Canvas.SetTop(button, area.Y);
            button.Click += (_, _) => action(); SceneHotspots.Children.Add(button);
            if (label == "挪开纸箱") {
                button.PreviewMouseLeftButtonDown += (_, e) => _boxDragStart = e.GetPosition(SceneCanvas);
                button.PreviewMouseLeftButtonUp += (_, e) => {
                    var start = _boxDragStart; _boxDragStart = null;
                    if (start != null && (e.GetPosition(SceneCanvas) - start.Value).Length > 18 && available) { e.Handled = true; button.ReleaseMouseCapture(); action(); }
                };
            }
            ConfigureSceneHint(button, (done ? "已查看 · " : "") + label);
        }
        if (_cozyStory == 1) {
            if (CozyBell.Completed) {
                Spot("看看窗外", new(85,140,245,95), () => BeginCozyAction("dailyWindow",135));
                Spot("玩一会纸箱", new(218,273,183,102), () => BeginCozyAction("dailyBox",290));
                Spot("靠在一起", new(665,189,129,83), () => BeginCozyAction("dailyCuddle",650));
            }
            if (!CozyBell.Found) {
                Spot("查看窗台", new(85, 140, 245, 95), () => BeginCozyAction("bell0", 135), CozyBell.Checked[0]);
                Spot("挪开纸箱", new(218, 273, 183, 102), () => BeginCozyAction("bell1", 290), CozyBell.Checked[1]);
                Spot("拨开靠垫", new(665, 189, 129, 83), () => BeginCozyAction("bell2", 650), CozyBell.Checked[2]);
                if (CozyBell.Revealed) {
                    var bell = CreateGift(StoryGame.Gifts[9], 44); Canvas.SetLeft(bell, 805); Canvas.SetTop(bell, 342); SceneEffects.Children.Add(bell);
                    Spot("拾起铃铛", new(800, 333, 75, 67), () => BeginCozyAction("pick", 675));
                }
            } else if (!CozyBell.Completed) Spot("挂好铃铛", new(720, 110, 80, 100), OfferCozyHang);
            if (CozyBell.Checked[1] && !CozyBell.Found) {
                var rope = new System.Windows.Shapes.Polyline { Points = new PointCollection { new(440,412), new(464,405), new(487,415), new(510,408) }, Stroke = Brushes.IndianRed, StrokeThickness = 3 }; SceneEffects.Children.Add(rope);
            }
            if (CozyBell.Completed) {
                var at = CozyBell.HungAt ?? 1; var bell = CreateGift(StoryGame.Gifts[9], 55);
                Canvas.SetLeft(bell, new double[] { 245, 850, 640 }[at]); Canvas.SetTop(bell, new double[] { 130, 245, 305 }[at]); SceneEffects.Children.Add(bell);
                Spot("碰一碰铃铛", new(new double[] { 240,840,630 }[at], new double[] { 120,235,295 }[at], 75, 75), () => {
                    var swing = new RotateTransform(0, 27, 0); bell.RenderTransform = swing;
                    swing.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-12, 12, TimeSpan.FromMilliseconds(300)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3) });
                    SpeakBriefly("这枚铃铛，又有了回家的位置。 ");
                }, true);
            }
        } else AddRainSceneHotspots(Spot);
    }
    private void ToggleCozyLamp()
    {
        if (!_cozyReplay && !Act(() => _game.SetLight(_cozyLamp ? RoomLight.Day : RoomLight.Night))) return;
        SceneBackdropPrevious.Source = SceneBackdrop.Source;
        _cozyLamp = !_cozyLamp; RefreshCozy();
        SceneBackdropPrevious.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450)));
    }
    private void BeginCozyAction(string action, double target)
    {
        if (_dialogue.IsOpen || _routine.Busy || RainAnimating || _cozyAction != null || _routine.Completed.Count > 0) return;
        _cozyAction = action; _routine.Request(HomeActivity.CozyInteraction, true, target); _poseUntil = DateTime.MinValue; RefreshCozy();
        SpeakBriefly(action == "rainEnter" ? "我回来啦，纸条还好好的。" : action == "rainCompany" ? "一起听听雨吧。" : action == "rainRest" ? "我想靠着你睡一会儿。" : "好，我过来看看。 ");
    }
    private bool CompleteCozy(HomeVisit visit)
    {
        if (_cozyStory == 0 || _cozyAction == null || visit.Activity != HomeActivity.CozyInteraction) return false;
        var action = _cozyAction; _cozyAction = null;
        if (visit.AttendedSeconds < 0.65) { RefreshCozy(); return true; }
        if (action.StartsWith("bell")) {
            var spot = action[^1] - '0'; string line = "";
            if (_cozyReplay) {
                CozyBell.Checked[spot] = true;
                if (CozyBell.Checked.All(x => x)) CozyBell.Revealed = true;
                line = spot == 0 ? "窗没开过。铃铛还在屋里。" : spot == 1 ? "纸箱底下露出了红绳，绳子被沙发脚勾过。" : CozyBell.Revealed ? "靠垫拨开了，沙发脚边露出金色的铃铛。" : "缝隙有点暗。先看看窗台和纸箱里的线索。";
                if (CozyBell.Revealed) line = "三处线索连起来了。沙发脚边露出了金色的铃铛，可以拾起来了。";
            } else if (!Act(() => line = _game.InspectBell((SearchSpot)spot))) { RefreshCozy(); return true; }
            RefreshCozy(); ShowCozyObjectFeedback(spot); SpeakBriefly(line);
            _speechUntil = _clock.Elapsed.TotalSeconds + 6;
        } else if (action == "pick") {
            if (_cozyReplay) CozyBell.Found = true;
            else if (!Act(_game.PickUpBell)) { RefreshCozy(); return true; }
            if (CozyBell.Found) OfferCozyHang();
        } else if (action.StartsWith("rain")) CompleteRainApproach(action);
        else if (action.StartsWith("daily")) {
            _pose = PetState.Petted; _poseUntil = DateTime.Now.AddSeconds(3);
            RefreshCozy();
            ShowCozyObjectFeedback(action == "dailyWindow" ? 0 : action == "dailyBox" ? 1 : 2);
            SpeakBriefly(action == "dailyWindow" ? "窗外还是那条路，身边还是你。" : action == "dailyBox" ? "这个纸箱，今天也归我。" : "再靠近一点，就一点。 ");
            if (action == "dailyCuddle") _sound?.Play(SoundCue.Purr);
        }
        return true;
    }
    private void OfferCozyHang()
    {
        if (!CozyBell.Found || CozyBell.Completed) return;
        var choices = Enumerable.Range(0,3).Select(i => ("挂在" + SlotNames[i], (Action)(() => {
            if (_cozyReplay) { CozyBell.Completed = true; CozyBell.HungAt = _game.Data.BellSearch.HungAt ?? i; }
            else if (!Act(() => _game.FinishBellSearch(i, DateTimeOffset.UtcNow))) return;
            RefreshCozy();
            SayInScene(_profile.Name, _cozyReplay ? "那天挂好的铃铛，声音一直留在记忆里。" : "挂好了。窗边吹来风的时候，我就想起我们一起找它的下午。", ("再坐一会儿", () => { }), ("看看门外的雨", () => StartCozy(2)), ("回到小窝", ExitCozy));
        }))).ToArray();
        SayInScene("找回铃铛", _cozyReplay ? "重温会保留原来的挂放位置。" : "挂在哪里呢？原位置的纪念物会收回收藏。", choices);
    }
    private void AdvanceCozyRain(int step, RainChoice? choice)
    {
        if (CozyRainStep != step) return;
        if (_cozyReplay) _rainSceneLocal.Step++;
        else { bool changed = false; if (!Act(() => changed = _game.AdvanceRain(step, choice, DateTimeOffset.UtcNow)) || !changed) { RefreshCozy(); if (step == 2) ShowCozyRainPage(); return; } }
        if (step == 2) {
            var ending = RainSceneData.Choice;
            _cozyLiving = _cozyReplay = true;
            _rainSceneLocal = new() { Started = true, SceneVersion = 1, Step = 1, Choice = ending };
            _rainActivity = null;
        }
        RefreshCozy();
        if (step == 0) SpeakBriefly("我回来了。纸条有一点湿，先陪我暖和起来吧。 ");
        else ShowCozyRainPage();
    }
    private void ShowCozyRainPage()
    {
        var step = CozyRainStep;
        var page = StoryGame.RainPageAt(step, RainSceneData.Choice);
        SayInScene(page.Title, page.Text, step == 2 ? ("留下这一晚", () => AdvanceCozyRain(2, null)) : ("继续陪伴", () => { }));
    }
    private void ExitCozy()
    {
        if (_routine.Busy) return;
        if (_cozyStory == 1 && !_cozyReplay && _game.BellActive && !Act(_game.PauseBellSearch)) return;
        CancelRainSceneAnimation();
        _cozyStory = 0; _cozyAction = null; _cozyReplay = false;
        _routine.Clear(); _routine.Completed.Clear(); EnterScenes();
    }
    private void CozyHints_Changed(object sender, RoutedEventArgs e) { if (_ready && _sceneMode) RefreshSceneHotspots(); }
    private void ShowCozyObjectFeedback(int spot)
    {
        // A short local highlight marks the object that responded, without blocking input.
        var area = spot switch { 0 => new Rect(85,140,245,95), 1 => new Rect(218,273,183,102), _ => new Rect(665,189,129,83) };
        var outline = new System.Windows.Shapes.Rectangle { Width = area.Width, Height = area.Height,
            RadiusX = 8, RadiusY = 8, Stroke = Brushes.LightGoldenrodYellow, StrokeThickness = 3, IsHitTestVisible = false };
        Canvas.SetLeft(outline, area.X); Canvas.SetTop(outline, area.Y); SceneEffects.Children.Add(outline);
        var fade = new DoubleAnimation(0.9, 0, TimeSpan.FromMilliseconds(700));
        fade.Completed += (_, _) => SceneEffects.Children.Remove(outline);
        outline.BeginAnimation(OpacityProperty, fade);
    }
}
