using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private readonly SceneDialogue _dialogue = new();
    private readonly List<(string Text, Action Run)> _dialogueChoices = [];
    private readonly BitmapImage[] _sceneArt = new BitmapImage[4];
    private bool _sceneMode;
    private int _sceneRoom;
    private double _speechUntil;
    private string _sceneEventKey = "";
    private int _sceneRevisit = -1;
    private string _sceneError = "";
    private static readonly string[] SceneNames = ["小窝 · 准备出发", "街角 · 店门口", "店里 · 柜台", "窗边 · 画桌"];

    private void InitializeScenes()
    {
        InitializeClassic();
        InitializeCozy();
        var names = new[] { "departure", "entrance", "counter", "drawing" };
        for (var i = 0; i < names.Length; i++) {
            var bitmap = new BitmapImage(new Uri($"pack://application:,,,/XiaoQiangPet;component/Assets/Story/{names[i]}-v08.png"));
            bitmap.Freeze(); _sceneArt[i] = bitmap;
        }
    }
    private void EnterScenes_Click(object sender, RoutedEventArgs e) => EnterScenes();
    private void EnterScenes()
    {
        _personalHomeSpot = -1;
        CancelRainSceneAnimation();
        _cozyStory = 0; _cozyAction = null;
        if (_libraryOpen) CloseLibrary();
        if (_game.Data.Destination is int destination) { EnterClassic(destination); return; }
        if (_game.IsAway && !_game.ShopActive || _game.BellActive || _game.VisitActive) {
            StatusText.Text = "请先完成或暂停当前故事，再进入串门场景。"; return;
        }
        _classicPlace = _classicReplay = _classicApproach = -1; _classicFreeReplay = false;
        if (!_sceneMode) {
            _routine.Clear(); _routine.Completed.Clear(); _pendingCare = null;
            Stage.Children.Remove(PetActor); SceneActors.Children.Add(PetActor);
            Canvas.SetTop(PetActor, 260);
        }
        _sceneMode = true; LegacyShell.Visibility = Visibility.Collapsed; SceneShell.Visibility = Visibility.Visible;
        _sceneRevisit = -1;
        SceneBagPanel.Visibility = Visibility.Collapsed;
        _dialogue.Clear(); _sceneEventKey = "";
        _sceneRoom = _game.ShopActive && _game.Data.Shop.Step > 0 ? Math.Clamp(_game.SuggestedShopSpot + 1, 1, 3) : 0;
        // Opening a view never changes a chapter's progress.
        if (_game.ShopActive) { OpenShopScene(); _sceneRoom = _game.Data.Shop.Step == 0 ? 0 : Math.Clamp(_game.SuggestedShopSpot + 1, 1, 3); }
        _x = _target = 140; _speed = 0;
        RefreshScene();
        SyncSceneStory();
    }
    private void LeaveScenes_Click(object sender, RoutedEventArgs e)
    {
        if (_cozyStory != 0) { ExitCozy(); if (_cozyStory != 0) return; }
        _classicPlace = _classicReplay = _classicApproach = -1;
        if (_libraryOpen) CloseLibrary();
        if (_game.ShopActive && !Act(_game.PauseShop)) return;
        _routine.Clear(); _routine.Completed.Clear(); _shopArrived = -1;
        _sceneRevisit = -1;
        _dialogue.Clear(); _sceneMode = false;
        SceneActors.Children.Remove(PetActor); Stage.Children.Insert(4, PetActor); Canvas.SetTop(PetActor, 177);
        SceneShell.Visibility = Visibility.Collapsed; LegacyShell.Visibility = Visibility.Visible;
        GameTabs.SelectedIndex = 0;
        ShowHome(); Refresh();
    }
    private void ScenePause_Click(object sender, RoutedEventArgs e)
    {
        if (_cozyStory != 0) { ExitCozy(); return; }
        if (_classicPlace >= 0) { ReturnClassicHome(); return; }
        if (_game.ShopActive && !Act(_game.PauseShop)) return;
        _routine.Clear(); _routine.Completed.Clear(); _shopArrived = -1;
        _sceneRevisit = -1;
        _dialogue.Clear(); _sceneEventKey = ""; _sceneRoom = 0;
        _target = _x; SceneBagPanel.Visibility = Visibility.Collapsed; RefreshScene();
        SayInScene(_profile.Name, "已经看过的角落都记住了。下次，我们再一起去。", ("好，先休息", () => { }));
    }
    private void SayInScene(string speaker, string text, params (string Text, Action Run)[] choices)
    {
        _dialogue.Open(speaker, Named(text)); _dialogueChoices.Clear(); _dialogueChoices.AddRange(choices);
        SceneSpeech.Visibility = Visibility.Collapsed; UpdateSceneDialogue(); RefreshSceneHotspots();
    }
    private void UpdateSceneDialogue()
    {
        var compact = !_dialogue.IsOpen && (_cozyStory != 0 || _classicPlace >= 0 || IsPersonalHome);
        SceneDialogPanel.Height = compact ? 96 : 138;
        Canvas.SetTop(SceneDialogPanel, compact ? 486 : 444);
        SceneSpeaker.Text = _dialogue.IsOpen ? _dialogue.Speaker : _classicPlace >= 0 ? StoryGame.Places[_classicPlace] : SceneNames[_sceneRoom];
        SceneLine.Text = _dialogue.IsOpen ? _dialogue.Text : _routine.Busy ? "小强正在走近，停稳后会回头看看你。" :
            _sceneRoom == 0 ? "背包挂在墙边，门外的朋友正等着我们。" : "风铃、纸袋和画本，各有一件小事等着你们。";
        ScenePage.Text = _dialogue.IsOpen ? $"{_dialogue.Page + 1} / {_dialogue.Count}" : $"发现 {_game.Data.Shop.Responses.Count(r => r != null)} / 3";
        if (_cozyStory != 0 && !_dialogue.IsOpen) { SceneSpeaker.Text = _profile.Name; SceneLine.Text = CozyHint; ScenePage.Text = _cozyLiving ? "日常陪伴" : _cozyReplay ? "重温 · 保留原结局" : _cozyStory == 1 ? $"线索 {CozyBell.Checked.Count(x => x)}/3" : $"雨夜 {CozyRainStep}/3"; }
        if (_classicPlace >= 0 && !_dialogue.IsOpen) {
            SceneLine.Text = _routine.Busy ? "小强正在走近，等它停下来看看。" : _classicFreeReplay ? "三个物品都可以重温，选择一个走近看看。" : "今天的故事，藏在" + ClassicObjects[_classicPlace][ClassicEpisode % 3] + "旁边。";
            ScenePage.Text = _classicFreeReplay || _classicReplay >= 0 ? "重温 · 保留原选择" : $"故事 {_game.Data.Chapters[_classicPlace]}/3";
        }
        SceneChoices.Children.Clear();
        if (IsPersonalHome && !_dialogue.IsOpen) {
            SceneSpeaker.Text = _profile.Name;
            SceneLine.Text = PersonalHomeHint;
            ScenePage.Text = $"共同回忆 {_game.Data.Memories.Count}";
        }
        void Choice(string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 2, 0, 0), MinHeight = 28, FontSize = 15 };
            button.Click += (_, _) => action(); SceneChoices.Children.Add(button);
        }
        if (!_dialogue.IsOpen) {
            if (IsPersonalHome) {
                if (_routine.Busy) Choice("先休息一下", () => { _personalHomeSpot = -1; _personalCareAction = null; _routine.Stop(); });
                else {
                    Choice("摸摸头", () => HomeSceneCare(false));
                    Choice("喂零食", () => HomeSceneCare(true));
                    Choice("一起玩", () => BeginPersonalCare(HomeCareAction.Play));
                    Choice("梳梳毛", () => BeginPersonalCare(HomeCareAction.Groom));
                    Choice("伸懒腰", () => BeginPersonalCare(HomeCareAction.Stretch));
                }
                return;
            }
            if (_cozyStory != 0) return;
            if (_classicPlace >= 0) return;
            if (_sceneRoom == 0) {
                if (!_game.IsAway && !_routine.Busy) {
                    Choice("摸摸头", () => HomeSceneCare(false));
                    Choice("准备零食", () => HomeSceneCare(true));
                }
                Choice("整理收藏", () => OpenLibrary(1));
                Choice("小巷地图", OpenWorldMap);
            }
            return;
        }
        if (!_dialogue.AtEnd) Choice("下一句  ›", () => { _dialogue.Next(); UpdateSceneDialogue(); });
        else {
            var revision = _dialogue.Revision;
            var choices = _dialogueChoices.Count == 0 ? new List<(string Text, Action Run)> { ("继续", () => { }) } : _dialogueChoices.ToList();
            foreach (var choice in choices) Choice(choice.Text, () => {
                if (!_dialogue.Close(revision)) return;
                _dialogueChoices.Clear(); UpdateSceneDialogue();
                choice.Run();
                _shopSuggestAt = _clock.Elapsed.TotalSeconds + 12;
                RefreshSceneHotspots();
            });
        }
    }
    private void RefreshScene()
    {
        if (!_sceneMode) return;
        if (!IsPersonalHome) HomeWellbeingPanel.Visibility = Visibility.Collapsed;
        RefreshRainSceneVisuals();
        SceneBackdropPrevious.BeginAnimation(OpacityProperty, null);
        SceneBackdropPrevious.Opacity = 0;
        SceneActors.IsHitTestVisible = _cozyStory == 0;
        if (_cozyStory != 0) { RefreshCozy(); return; }
        if (_classicPlace >= 0) { RefreshClassic(); return; }
        if (IsPersonalHome) { RefreshPersonalHome(); return; }
        HomeWellbeingPanel.Visibility = Visibility.Collapsed;
        ScenePause.Content = "先回家";
        SceneBackdrop.Source = _sceneArt[_sceneRoom]; SceneLocation.Text = SceneNames[_sceneRoom];
        ScenePause.IsEnabled = _game.ShopUnfinished || _sceneRoom > 0;
        SceneStatus.Text = _game.LastSavedAt is { } saved ? $"已保存 {saved:HH:mm:ss} · 回忆 {_game.Data.Memories.Count}" : "小强带你去串门";
        UpdateSceneDialogue(); RefreshSceneHotspots();
    }
    private void RefreshSceneHotspots()
    {
        if (!_sceneMode) return;
        if (_cozyStory != 0) { RefreshCozyHotspots(); return; }
        if (_classicPlace >= 0) { RefreshClassicHotspots(); return; }
        if (IsPersonalHome) { RefreshPersonalHomeHotspots(); return; }
        SceneHotspots.Children.Clear();
        var available = !_dialogue.IsOpen && !_routine.Busy && _routine.Completed.Count == 0 && SceneBagPanel.Visibility != Visibility.Visible;
        void Hotspot(string name, Rect area, Action action, bool enabled = true, string? symbol = null)
        {
            var button = new Button { Width = area.Width, Height = area.Height, ToolTip = name, IsEnabled = available && enabled,
                Style = (Style)FindResource("HotspotStyle"), FocusVisualStyle = null };
            if (symbol != null) {
                button.Style = null; button.Content = symbol; button.FontSize = 26; button.Padding = new Thickness(0);
                button.Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
            }
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            ConfigureSceneHint(button, name);
            button.Click += (_, _) => { SceneEffects.Children.Clear(); action(); };
            Canvas.SetLeft(button, area.X); Canvas.SetTop(button, area.Y); SceneHotspots.Children.Add(button);
        }
        if (_sceneRoom == 0) {
            Hotspot("打开背包", new(425, 80, 105, 140), OpenSceneBag);
            Hotspot("带上毛巾", new(384, 267, 71, 47), () => SelectSceneItem(ShopItem.Towel));
            Hotspot("带上零食", new(455, 275, 55, 36), () => SelectSceneItem(ShopItem.Snack));
            Hotspot("看看小巷地图", new(162, 42, 198, 140), OpenWorldMap);
            Hotspot("打开门出发", new(793, 53, 177, 346), OpenWorldMap);
            if (_game.Data.Shop.Step == 4) Hotspot("看看掌印相框", new(635, 180, 120, 105), () => SayInScene(_profile.Name, _game.ShopEnding));
            ShowSceneFrame();
        } else {
            var spot = _sceneRoom - 1;
            var area = spot switch { 0 => new Rect(266, 50, 70, 182), 1 => new Rect(386, 244, 92, 103), _ => new Rect(419, 211, 259, 49) };
            Hotspot(StoryGame.ShopSpots[spot], area, () => InteractSceneSpot(spot));
            Hotspot("回到上一处", new(12, 344, 44, 54), () => TravelScene(_sceneRoom - 1), _sceneRoom > 1, "‹");
            Hotspot("走向下一处", new(998, 344, 44, 54), () => TravelScene(_sceneRoom + 1), _sceneRoom < 3, "›");
            if (_sceneRoom == 1) Hotspot("推门进店", new(680, 100, 230, 285), () => TravelScene(2));
            if (_sceneRoom == 2) Hotspot("和老板说话", new(716, 110, 135, 120), () => SayInScene("鱼店老板", "袋子是空的，给小强留着玩。你们想坐多久都可以。"));
            if (_sceneRoom == 3) Hotspot("和孩子说话", new(557, 70, 144, 130), () => SayInScene("孩子", "我把颜料收起来了。今天的这一页，留给我们一起画。"));
        }
    }
    private bool EnsureSceneChapter()
    {
        if (_game.Data.Shop.Step == 4) { SayInScene(_profile.Name, "今天的相框已经带回家。可以去回忆册看看那段午后。 "); return false; }
        if (!_game.Data.Shop.Started) { if (!Act(_game.StartShop) || !_game.ShopActive) return false; OpenShopScene(); }
        else if (!_game.ShopActive) { if (!Act(_game.ResumeShop) || !_game.ShopActive) return false; OpenShopScene(); }
        return true;
    }
    private void OpenSceneBag()
    {
        if (!EnsureSceneChapter()) return;
        if (_game.Data.Shop.Step != 0) { DepartScene(); return; }
        SceneBagItems.Children.Clear();
        foreach (var item in Enum.GetValues<ShopItem>()) {
            var radio = new RadioButton { Content = StoryGame.ShopItemNames[(int)item], FontSize = 18, Padding = new Thickness(10), Margin = new Thickness(0, 6, 0, 6), GroupName = "SceneItem", IsChecked = _game.Data.Shop.Item == item };
            radio.Click += (_, _) => { SelectSceneItem(item); };
            SceneBagItems.Children.Add(radio);
        }
        SceneBagPanel.Visibility = Visibility.Visible; RefreshSceneHotspots();
    }
    private void CloseBag_Click(object sender, RoutedEventArgs e) { SceneBagPanel.Visibility = Visibility.Collapsed; RefreshSceneHotspots(); }
    private void SelectSceneItem(ShopItem item)
    {
        if (!EnsureSceneChapter()) return;
        if (_game.Data.Shop.Step != 0) { SayInScene(_profile.Name, "东西已经装好啦。推开门，我们接着走。 "); return; }
        if (!Act(() => _game.SelectShopItem(item))) return;
        SceneBagPanel.Visibility = Visibility.Collapsed;
        SpeakBriefly("装好了：" + StoryGame.ShopItemNames[(int)item]);
        RefreshScene();
    }
    private void DepartScene()
    {
        if (_game.Data.Shop.Step == 4) {
            _sceneRoom = 1; _x = _target = 130; _speed = 0; RefreshScene();
            SayInScene(_profile.Name, "再走一遍那天的路吧。已经留下的回忆，不会被这次重游改写。 "); return;
        }
        if (!EnsureSceneChapter()) return;
        if (_game.Data.Shop.Step == 0) {
            if (_game.Data.Shop.Item == null) { OpenSceneBag(); return; }
            bool entered = false; if (!Act(() => entered = _game.EnterShop()) || !entered) return;
        }
        _sceneRoom = 1; _x = _target = 130; _speed = 0; _sceneEventKey = "";
        RefreshScene(); SyncSceneStory();
    }
    private void TravelScene(int room)
    {
        if (_dialogue.IsOpen || _routine.Busy || _game.Data.Shop.Pending >= 0 || room is < 1 or > 3) return;
        _sceneRoom = room; _x = _target = room > 1 ? 100 : 780; _speed = 0;
        SceneEffects.Children.Clear(); SceneSpeech.Visibility = Visibility.Collapsed;
        SceneBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(220)));
        RefreshScene();
    }
    private void InteractSceneSpot(int spot)
    {
        if (_game.Data.Shop.Step == 4 && !_dialogue.IsOpen && !_routine.Busy && _routine.Completed.Count == 0) {
            _sceneRoom = spot + 1; _sceneRevisit = spot;
            _routine.Request((HomeActivity)((int)HomeActivity.ShopDoor + spot), true, new double[] { 220, 350, 500 }[spot]);
            SpeakBriefly("这里还记得我们。走近一点看看。 "); RefreshScene(); return;
        }
        if (!_game.ShopActive || _game.Data.Shop.Step != 1 || _dialogue.IsOpen || _routine.Busy) return;
        if (_game.Data.Shop.Responses[spot] != null) { AnimateSceneObject(spot); SayInScene(_profile.Name, "这里已经熟悉了。" + _game.ShopSpotText(spot)); return; }
        _sceneRoom = spot + 1;
        SpeakBriefly(spot == 0 ? "叮。听见了吗？" : spot == 1 ? "这个纸袋，可以看看吗？" : "这页画的是我们吗？");
        ApproachShop(spot); RefreshScene();
    }
    private void SpeakBriefly(string text)
    {
        SceneSpeechText.Text = Named(text); SceneSpeech.Visibility = Visibility.Visible;
        Canvas.SetLeft(SceneSpeech, Math.Clamp(_x + 40, 20, 770)); _speechUntil = _clock.Elapsed.TotalSeconds + 3;
    }
    private void CompleteSceneRevisit(HomeVisit visit)
    {
        if (!_sceneMode || _sceneRevisit < 0 || visit.AttendedSeconds < 2.4 || (int)visit.Activity != (int)HomeActivity.ShopDoor + _sceneRevisit) return;
        var spot = _sceneRevisit; _sceneRevisit = -1;
        AnimateSceneObject(spot); SayInScene(_profile.Name, _game.ShopSpotText(spot) + "那天的事情，像是又回到了眼前。");
    }
    private void SyncSceneStory()
    {
        if (!_sceneMode || _classicPlace >= 0 || _dialogue.IsOpen || !_game.ShopActive) return;
        var s = _game.Data.Shop;
        var key = $"{s.Step}:{_shopArrived}";
        if (_sceneEventKey == key) return;
        _sceneEventKey = key;
        if (s.Step == 0) return;
        if (s.Step == 1 && _shopArrived < 0) {
            if (s.Responses.All(r => r == null) && s.Pending < 0) SayInScene("旁白", _game.ShopGreeting);
        } else if (s.Step == 1 && _shopArrived >= 0) {
            var spot = _shopArrived; AnimateSceneObject(spot);
            SayInScene(spot == 0 ? _profile.Name : spot == 1 ? "鱼店老板" : "孩子", _game.ShopSpotText(spot),
                ("轻声鼓励它", () => RespondScene(spot, ShopResponse.Encourage)),
                ("陪它慢慢适应", () => RespondScene(spot, ShopResponse.Wait)));
        } else if (s.Step == 2) SayInScene("鱼店老板", "今天的角落都认识啦。我要整理一下纸袋，孩子还想和你们看画本。你们想留下哪一种回忆？",
            ("一起整理纸袋", () => { if (Act(() => _game.ChooseShopEnding(true))) { _sceneRoom = 2; _sceneEventKey = ""; RefreshScene(); SyncSceneStory(); } }),
            ("陪孩子看画本", () => { if (Act(() => _game.ChooseShopEnding(false))) { _sceneRoom = 3; _sceneEventKey = ""; RefreshScene(); SyncSceneStory(); } }));
        else if (s.Step == 3) SayInScene("旁白", _game.ShopEnding, ("带着相框回家", FinishSceneChapter));
    }
    private void RespondScene(int spot, ShopResponse response)
    {
        bool changed = false;
        if (!Act(() => changed = _game.RespondShop(spot, response, _shopAttended)) || !changed) { _sceneEventKey = ""; SyncSceneStory(); return; }
        _shopArrived = -1; _shopAttended = 0; _sceneEventKey = "";
        SayInScene(_profile.Name, response == ShopResponse.Wait ? "你没有催，我就敢慢慢靠近了。下一个地方，也陪我去吧。" : "听见你的声音，就没有那么紧张了。今天又多认识了一个角落。", ("继续探索", () => { RefreshScene(); SyncSceneStory(); }));
    }
    private void FinishSceneChapter()
    {
        bool changed = false;
        if (!Act(() => changed = _game.FinishShop(DateTimeOffset.UtcNow)) || !changed) { _sceneEventKey = ""; SyncSceneStory(); return; }
        _routine.Clear(); _routine.Completed.Clear(); _sceneRoom = 0; _x = _target = 350;
        RefreshScene(); SayInScene(_profile.Name, "相框带回来啦。脸很严肃，今天的心却很软。", ("把相框摆好", () => {
            var slot = Array.IndexOf(_game.Data.Placements, StoryGame.ShopGift);
            if (slot < 0) slot = Array.FindIndex(_game.Data.Placements, string.IsNullOrEmpty);
            if (slot < 0) SayInScene("旁白", "家里的位置都摆满了。相框已放入收藏，你可以在那里决定替换哪一件。 ");
            else if (Act(() => _game.Place(StoryGame.ShopGift, slot))) { ShowSceneFrame(); SpeakBriefly("我们的午后，留在家里了。"); }
        }));
    }
    private void ShowSceneFrame()
    {
        if (IsPersonalHome) { ShowPersonalKeepsakes(); return; }
        SceneEffects.Children.Clear();
        for (var i = 0; i < 3; i++) {
            var gift = _game.Data.Placements[i];
            if (gift.Length == 0) continue;
            var art = CreateGift(gift, 76);
            Canvas.SetLeft(art, new double[] { 180, 660, 910 }[i]);
            Canvas.SetTop(art, new double[] { 206, 200, 420 }[i]); SceneEffects.Children.Add(art);
        }
    }
    private void HomeSceneCare(bool snack)
    {
        if (!snack && PetPersonalBed()) return;
        if (_cozyStory != 0) return;
        if (_libraryOpen || _classicPlace >= 0 || _sceneRoom != 0 || _dialogue.IsOpen || _routine.Busy || _game.IsAway || _game.BellActive || _game.VisitActive) return;
        if (!Act(_game.Care)) return;
        if (IsPersonalHome && !Act(() => _game.CareAtHome(snack ? HomeCareAction.Feed : HomeCareAction.Pet, DateTimeOffset.UtcNow))) return;
        RefreshWellbeing();
        _pose = snack ? PetState.Eating : PetState.Petted; _poseUntil = DateTime.Now.AddSeconds(2.5);
        _target = _x;
        _sound?.Play(snack ? SoundCue.Meow : SoundCue.Purr);
        if (IsPersonalHome) {
            SpeakBriefly(snack ? "好吃！现在肚子舒服多了。" : "呼噜……再摸一下也可以。 ");
            return;
        }
        SayInScene(_profile.Name, snack ? "带上你准备的零食，今天出门也更有勇气了。" : "再摸一下也不是不行。你在的时候，我就很安心。", ("陪你坐一会儿", () => { }));
    }
    private void AnimateSceneObject(int spot)
    {
        SceneEffects.Children.Clear();
        if (spot == 0) {
            var rings = new TextBlock { Text = "♪", FontSize = 38, Foreground = Brushes.Goldenrod };
            Canvas.SetLeft(rings, 323); Canvas.SetTop(rings, 115); SceneEffects.Children.Add(rings);
            var move = new TranslateTransform(); rings.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -22, TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) });
        } else if (spot == 1) {
            var flap = new Polygon { Points = new PointCollection { new(0,0), new(78,0), new(66,13), new(12,13) },
                Fill = new SolidColorBrush(Color.FromRgb(189, 150, 102)), Stroke = new SolidColorBrush(Color.FromRgb(151, 116, 77)), StrokeThickness = 1 };
            Canvas.SetLeft(flap, 395); Canvas.SetTop(flap, 247); SceneEffects.Children.Add(flap);
            var fold = new ScaleTransform(1, 0.2); flap.RenderTransform = fold;
            fold.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromSeconds(0.45)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3) });
        } else {
            var page = new Border { Width = 115, Height = 39, Background = Brushes.WhiteSmoke, BorderBrush = Brushes.CadetBlue, BorderThickness = new Thickness(1), Child = new TextBlock { Text = "我们的午后", FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            Canvas.SetLeft(page, 532); Canvas.SetTop(page, 219); SceneEffects.Children.Add(page);
            var scale = new ScaleTransform(0.05, 1); page.RenderTransform = scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.05, 1, TimeSpan.FromMilliseconds(600)));
        }
    }
    private void TickScenes()
    {
        TickRainScene();
        if (!_sceneMode || WindowState == WindowState.Minimized) return;
        if (SceneSpeech.Visibility == Visibility.Visible && _clock.Elapsed.TotalSeconds > _speechUntil) SceneSpeech.Visibility = Visibility.Collapsed;
        SyncSceneStory();
        SceneStatus.Text = _sceneError.Length > 0 ? _sceneError : StatusText.Text;
    }
}
