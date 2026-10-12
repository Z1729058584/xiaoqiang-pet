using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private int _classicPlace = -1, _classicReplay = -1, _classicApproach = -1;
    private bool _classicFreeReplay;
    private readonly BitmapImage[] _classicArt = new BitmapImage[3];
    private static readonly string[][] ClassicObjects = [["门缝的小票", "蓝色纽扣", "小帮手门牌"], ["风筝", "明信片", "合照相机"], ["种子纸袋", "花盆", "花园钥匙"]];
    private static readonly Rect[][] ClassicAreas = [
        [new(235, 245, 65, 38), new(412, 215, 90, 65), new(718, 215, 70, 60)],
        [new(135, 25, 155, 175), new(505, 230, 80, 40), new(780, 165, 105, 190)],
        [new(200, 185, 80, 90), new(420, 215, 250, 130), new(770, 125, 50, 105)] ];

    private void InitializeClassic()
    {
        var files = new[] { "fish-classic-v10", "roof-v10", "garden-v10" };
        for (var i = 0; i < 3; i++) {
            var image = new BitmapImage(new Uri($"pack://application:,,,/XiaoQiangPet;component/Assets/Story/{files[i]}.png"));
            image.Freeze(); _classicArt[i] = image;
        }
    }
    private void OpenWorldMap()
    {
        if (_game.Data.Destination is int active) { EnterClassic(active); return; }
        if (_game.ShopActive) { DepartScene(); return; }
        var choices = new List<(string Text, Action Run)>();
        for (var i = 0; i < 3; i++) {
            var place = i;
            var completed = _game.Data.Chapters[i] >= 3;
            var unlocked = _game.Unlocked(i);
            var state = completed ? "已完成 · 重游" : unlocked ? $"{_game.Data.Chapters[i]}/3" : "尚未解锁";
            choices.Add(($"{StoryGame.Places[i]} · {state}", () => OpenClassicFromMap(place)));
        }
        choices.Add(("一起去串门", DepartScene));
        choices.Add(("留在家里", () => { }));
        SayInScene("小巷地图", "鱼店老板认识屋顶的邻居，邻居又提起街角的花园。一条小路，把大家的日子连起来。已完成的故事可以在回忆册重温。", choices.ToArray());
    }
    private void OpenClassicFromMap(int place)
    {
        if (place is < 0 or > 2) return;
        if (!_game.Unlocked(place)) {
            var previous = StoryGame.Places[place - 1];
            SayInScene("小巷地图", $"通往{StoryGame.Places[place]}的路还没标出来。先在{previous}完成一段故事，朋友会告诉你下一条路。", ("返回地图", OpenWorldMap));
            return;
        }
        if (_game.Data.Chapters[place] >= 3) { EnterClassic(place, freeReplay: true); return; }
        StartClassic(place);
    }
    private void StartClassic(int place)
    {
        if (place is < 0 or > 2 || !_game.Unlocked(place)) { OpenClassicFromMap(place); return; }
        if (_game.Data.Chapters[place] >= 3) { EnterClassic(place, freeReplay: true); return; }
        if (_game.IsAway || _game.BellActive || _game.VisitActive) {
            SayInScene(_profile.Name, "还有一件正在发生的事。完成或暂停后，我们再走这条路。", ("知道了", () => { })); return;
        }
        if (_game.Data.Care == 0) { SayInScene(_profile.Name, "出门前，先摸摸头或准备一点零食，给我一点勇气吧。 "); return; }
        if (!Act(() => _game.Depart(place, DateTimeOffset.UtcNow)) || _game.Data.Destination != place) return;
        EnterClassic(place);
    }
    private void EnterClassic(int place, int replay = -1, bool freeReplay = false)
    {
        if (place is < 0 or > 2) return;
        if (_libraryOpen) CloseLibrary();
        if (!_sceneMode) {
            Stage.Children.Remove(PetActor); SceneActors.Children.Add(PetActor); Canvas.SetTop(PetActor, 260);
        }
        _sceneMode = true; _classicPlace = place; _classicReplay = replay; _classicFreeReplay = freeReplay; _classicApproach = -1;
        _cozyStory = 0; _cozyAction = null;
        _sceneRoom = 0; _sceneRevisit = -1; _fish = true;
        _routine.Clear(); _routine.Completed.Clear(); _pendingCare = null; _returnHomeAt = 0;
        _dialogue.Clear(); SceneEffects.Children.Clear(); SceneBagPanel.Visibility = Visibility.Collapsed;
        LegacyShell.Visibility = Visibility.Collapsed; SceneShell.Visibility = Visibility.Visible;
        _x = _target = 100; _speed = 0;
        RefreshScene();
        SayInScene("旁白", freeReplay ? "这里的三个故事都留在原处。点击场景里的物品，可以重温当时的选择；这次不会改写回忆或再次领取奖励。" : replay >= 0 ? "沿着那天的脚印，再走一次。回忆保留着你当时的选择。" : new[] {
            "门口传来熟悉的招呼声。小强放慢脚步，看看今天店里有什么需要帮忙。",
            "顺着老板指的楼梯上来，风一下子变得很近。晾衣绳边，有人留下了一个小心愿。",
            "邻居说的花园就在街角。雨停了，小路还亮着水光，长椅和花盆旁都有新的故事。" }[place]);
    }
    private int ClassicEpisode => _classicReplay >= 0 ? _classicReplay : _classicPlace * 3 + Math.Min(2, _game.Data.Chapters[_classicPlace]);
    private void RefreshClassic()
    {
        SceneBackdrop.Source = _classicArt[_classicPlace];
        SceneLocation.Text = StoryGame.Places[_classicPlace] + (_classicFreeReplay ? " · 自由重游" : _classicReplay >= 0 ? " · 重温" : " · " + StoryGame.Episodes[ClassicEpisode].Title);
        ScenePause.IsEnabled = true;
        UpdateSceneDialogue(); RefreshClassicHotspots();
    }
    private void RefreshClassicHotspots()
    {
        ScenePause.Content = _game.Data.Destination != null ? "行程说明" : "回家";
        ScenePause.IsEnabled = !_routine.Busy && _classicApproach < 0;
        SceneHotspots.Children.Clear(); SceneEffects.Children.Clear();
        for (var i = 0; i < 3; i++) {
            var spot = i; var area = ClassicAreas[_classicPlace][i];
            var button = new Button { Width = area.Width, Height = area.Height, Margin = new Thickness(0),
                Style = (Style)FindResource("HotspotStyle"), ToolTip = ClassicObjects[_classicPlace][i],
                IsEnabled = !_dialogue.IsOpen && !_routine.Busy && _classicApproach < 0 };
            System.Windows.Automation.AutomationProperties.SetName(button, ClassicObjects[_classicPlace][i]);
            ConfigureSceneHint(button, ClassicObjects[_classicPlace][i]);
            Canvas.SetLeft(button, area.X); Canvas.SetTop(button, area.Y);
            button.Click += (_, _) => InspectClassic(spot); SceneHotspots.Children.Add(button);
        }
    }
    private void InspectClassic(int spot)
    {
        if (_classicPlace < 0 || spot is < 0 or > 2 || _dialogue.IsOpen || _routine.Busy || _classicApproach >= 0) return;
        if (!_classicFreeReplay && _classicReplay < 0 && _game.Data.Destination == null) { ReturnClassicHome(); return; }
        _classicApproach = spot;
        var area = ClassicAreas[_classicPlace][spot];
        _routine.Request(HomeActivity.ShopDoor, true, area.X + area.Width / 2 - 65);
        SpeakBriefly("我走近一点看看。"); RefreshClassic();
    }
    private void CompleteClassic(HomeVisit visit)
    {
        if (_classicPlace < 0 || _classicApproach < 0 || visit.Activity != HomeActivity.ShopDoor || visit.AttendedSeconds < 2.4) return;
        var spot = _classicApproach; _classicApproach = -1;
        var episode = _classicFreeReplay ? _classicPlace * 3 + spot : ClassicEpisode;
        var story = StoryGame.Episodes[episode];
        if (spot != episode % 3) {
            SayInScene(_profile.Name, $"{ClassicObjects[_classicPlace][spot]}还在这里。今天先去看看{ClassicObjects[_classicPlace][episode % 3]}吧。 "); return;
        }
        if (_classicFreeReplay || _classicReplay >= 0) {
            var memory = _game.Data.Memories.FirstOrDefault(m => m.Gift == story.Gift);
            SayInScene(story.Title, story.Body, ("想起那天", () => SayInScene("那天的我们", memory?.Text ?? "这一页还没有留下回忆。", _classicFreeReplay ? ("继续看看", () => { }) : ("回家", ReturnClassicHome)))); return;
        }
        if (_game.Data.ReturnAt > DateTimeOffset.UtcNow) {
            SayInScene(_profile.Name, "朋友还在忙，我们先看看周围。等一会儿，再来这里打个招呼。 "); return;
        }
        SayInScene(story.Title, _game.Recollection + "\n" + story.Body,
            (story.A, () => ResolveClassic(episode, true)), (story.B, () => ResolveClassic(episode, false)));
    }
    private void ResolveClassic(int episode, bool first)
    {
        var story = StoryGame.Episodes[episode];
        if (_classicReplay >= 0 || _game.Current?.Gift != story.Gift || _game.Data.ReturnAt > DateTimeOffset.UtcNow) return;
        var before = _game.Data.Memories.Count;
        if (!Act(() => _game.Resolve(first, DateTimeOffset.UtcNow)) || _game.Data.Memories.Count == before) return;
        SayInScene(story.Title, (first ? story.EndA : story.EndB) + $"\n带回了「{story.Gift}」。", ("带着回忆回家", ReturnClassicHome));
    }
    private void ReturnClassicHome()
    {
        if (_game.Data.Destination != null) {
            SayInScene(_profile.Name, "今天的事情还没讲完。可以先打开收藏或关掉窗口，下次接着走。", ("继续看看", () => { })); return;
        }
        _classicPlace = _classicReplay = _classicApproach = -1; _classicFreeReplay = false;
        _routine.Clear(); _routine.Completed.Clear(); _fish = false;
        EnterScenes();
        var choices = new List<(string Text, Action Run)> { ("摆放纪念物", () => OpenLibrary(1)), ("看看地图", OpenWorldMap) };
        if (_game.CanStartRain || _game.Data.Rain.Started && !_game.RainCompleted) choices.Add(("听听门外的雨", () => StartCozy(2)));
        SayInScene(_profile.Name, "我回来啦。把今天的小东西放好，再看看下一条路吧。", choices.ToArray());
    }
    private void ReplayClassic(int episode)
    {
        if (_game.IsAway || _game.BellActive || _game.VisitActive || !_game.Data.Memories.Any(m => m.Gift == StoryGame.Episodes[episode].Gift)) return;
        EnterClassic(episode / 3, episode);
    }
}
