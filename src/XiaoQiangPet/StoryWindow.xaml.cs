using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow : Window
{
    private readonly System.Threading.Mutex _windowLock = new(false, "XiaoQiangPet.SecretLife.WindowLock" + StoryGame.InstanceSuffix);
    private readonly StoryGame _game;
    private readonly PetProfile _profile;
    private PetSkinDefinition _skin;
    private readonly Dictionary<string, BitmapImage> _images = new();
    private Dictionary<string, double> _frameScales = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private PetState _pose = PetState.Idle;
    private DateTime _poseUntil;
    private int _tick;
    private bool _ready;
    private bool _showingEvent;
    private IDisposable? _agentRegistration;

    public StoryWindow(PetProfile profile, string skinId)
    {
        InitializeComponent();
        Closed += (_, _) => _homeReactionAudio.Cancel();
        _profile = profile.Clone();
        _profile.Normalize();
        _skin = PetSkinService.Get(skinId);
        var root = Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet");
        _game = new StoryGame(Path.Combine(root, "secret-life-v1.json"));
        bool ownsLock;
        try { ownsLock = _windowLock.WaitOne(0); }
        catch (System.Threading.AbandonedMutexException) { ownsLock = true; }
        if (!ownsLock) {
            _windowLock.Dispose();
            Loaded += (_, _) => { MessageBox.Show("秘密生活已经在另一个窗口打开，请回到原窗口继续。", "小强"); Close(); };
            return;
        }
        // Reload after acquiring the lock so two entry points cannot overwrite one another.
        _game = new StoryGame(Path.Combine(root, "secret-life-v1.json"));
        _agentRegistration = StoryAgentService.RegisterActive(_game, () => Refresh(),
            work => Dispatcher.CheckAccess() ? work() : Dispatcher.Invoke(work),
            work => Dispatcher.CheckAccess() ? work() : Dispatcher.Invoke(work),
            GetAgentUiState, ExecuteAgentUiAction);
        Closed += (_, _) => { _agentRegistration?.Dispose(); _windowLock.ReleaseMutex(); _windowLock.Dispose(); };
        var sprites = PetSpriteLoader.Load(_skin);
        foreach (var frame in sprites.Images) _images.Add(frame.Key, frame.Value);
        _frameScales = sprites.FrameScales;
        HomeTitle.Text = $"{_profile.Name}的小窝";
        Bubble.Text = _profile.HasHabit("贪吃") ? "零食可以带两份。不是我贪心。" : "你忙的时候，我也有自己的小日子。";
        _ready = true;
        InitializeStage();
        InitializeScenes();
        InitializeNaming(root);
        SizeChanged += (_, _) => StageView.MaxHeight = Math.Clamp(ActualHeight * 0.34, 190, 352);
        _timer.Tick += Tick;
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Refresh();
        if (_game.Data.FollowUp.Started && _game.Data.FollowUp.Step < 3) GameTabs.SelectedIndex = 3;
        if (_game.BellActive) GameTabs.SelectedIndex = 5;
        else if (_game.Data.Rain.Started && !_game.RainCompleted) GameTabs.SelectedIndex = 6;
        if (_game.VisitActive) GameTabs.SelectedIndex = 7;
        if (_game.ShopActive) GameTabs.SelectedIndex = 8;
        if ((!_game.IsAway || _game.ShopActive || _game.Data.Destination != null) && !_game.BellActive && !_game.VisitActive) EnterScenes();
        if (!_game.IsAway && !_game.VisitActive && (_game.BellActive || _game.Data.Rain.Started && !_game.RainCompleted)) {
            _routine.Clear(); _routine.Completed.Clear(); StartCozy(_game.BellActive ? 1 : 2);
        }
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (_libraryOpen) return;
        TickHome();
        TickShop();
        TickScenes();
        UpdateBellActivity();
        UpdateVisitStatus();
        TickV04();
        if (++_tick % 8 == 0) {
            TickPersonalReaction();
            UpdateCountdown();
            var available = _game.Current != null && _game.Data.ReturnAt <= DateTimeOffset.UtcNow;
            if (available != _showingEvent) Refresh();
        }
        if (_tick % 250 == 0 && !_game.IsAway && !_game.ShopActive) {
            try { if (_game.AdvanceWellbeing(DateTimeOffset.UtcNow)) RefreshWellbeing(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                StatusText.Text = "状态暂未保存，请检查存档目录。";
            }
        }
    }
    private void UpdateCountdown()
    {
        if (_game.Data.Destination is int p) {
            var seconds = Math.Max(0, (int)Math.Ceiling((_game.Data.ReturnAt!.Value - DateTimeOffset.UtcNow).TotalSeconds));
            StatusText.Text = seconds > 0 ? $"{_profile.Name}正在{StoryGame.Places[p]}散步 · 约 {seconds} 秒后回来" : "它回来了，有一件事想问问你。";
        } else StatusText.Text = _game.ShopActive ? "街角小店 · 进度已记下，可以暂停后回家。" : _game.Data.FollowUp.Started && _game.Data.FollowUp.Step < 3 ? "老板没来开门的那天 · 故事已记下，下次可以接着讲。" : "故事会记在这里。关掉窗口也没关系，下次再见。";
        if (_game.LastSavedAt is { } saved) StatusText.Text += $"  ·  已保存 {saved:HH:mm:ss}";
    }
    private bool Act(Action action)
    {
        try { action(); _sceneError = ""; Refresh(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _sceneError = StatusText.Text = "存档没有成功，这次操作未生效。请检查磁盘空间或目录权限后重试。"; SceneStatus.Text = _sceneError; return false; }
    }
    private void Care(PetState pose, string phrase)
    {
        _replayIndex = -1;
        if (_game.IsAway || _game.BellActive || _game.VisitActive) return;
        if (pose == PetState.Petted && _routine.Activity == HomeActivity.Bed && _routine.Phase is HomePhase.Entering or HomePhase.Staying) {
            _routine.PetBeforeSleep(); Bubble.Text = "嗯，就这样。今晚也会睡得很安心。";
            if (!_ambientPurr) _sound?.Play(SoundCue.Purr); return;
        }
        if (_routine.Busy) { _pendingCare = (pose, phrase); _routine.Stop(); Bubble.Text = "等我下来，再靠近一点。"; return; }
        if (!Act(_game.Care)) return;
        ShowHome();
        if (pose == PetState.Petted) { RequestHome(HomeActivity.Cuddle); return; }
        _target = _x;
        _sound?.Play(pose == PetState.Petted ? SoundCue.Purr : SoundCue.Meow);
        _pose = pose; _poseUntil = DateTime.Now.AddSeconds(2.5); Bubble.Text = phrase;
    }
    private void Pet_Click(object sender, RoutedEventArgs e)
    {
        if (_sceneMode) { HomeSceneCare(false); return; }
        Care(PetState.Petted, "再摸一下也不是不行。今天的勇气够用了。");
    }
    private void Snack_Click(object sender, RoutedEventArgs e) => Care(PetState.Eating, "装好了。万一朋友也饿呢。");
    private void Box_Click(object sender, RoutedEventArgs e)
    {
        if (_game.VisitActive) { TourVisit(1); return; }
        if (_game.BellActive) { InspectSpot(SearchSpot.Box); return; }
        if (!_game.IsAway && Act(_game.Care)) RequestHome(HomeActivity.Box);
    }
    private void ChoiceA_Click(object sender, RoutedEventArgs e) => Resolve(true);
    private void ChoiceB_Click(object sender, RoutedEventArgs e) => Resolve(false);
    private void Resolve(bool first)
    {
        if (_replayIndex >= 0) {
            var episode = StoryGame.Episodes[_replayIndex];
            StoryTitle.Text = "重温 · " + episode.Title;
            StoryBody.Text = Named(first ? episode.EndA : episode.EndB);
            ChoiceA.Visibility = ChoiceB.Visibility = Visibility.Collapsed;
            _target = first ? 530 : 210;
            _replayIndex = -1;
            Bubble.Text = "这是已经走过的故事。回忆不会改写你的收藏。";
            return;
        }
        var before = _game.Data.Memories.Count;
        var wasFish = _game.Data.Destination == 0;
        if (!Act(() => _game.Resolve(first, DateTimeOffset.UtcNow)) || before == _game.Data.Memories.Count) return;
        if (wasFish) { ShowFish(); _target = first ? 530 : 210; _returnHomeAt = _clock.Elapsed.TotalSeconds + 4; }
        else { ShowHome(); _sound?.Play(SoundCue.Meow); }
        if (_game.Data.Destination == null && _game.Data.Memories.LastOrDefault() is { } memory) {
            StoryTitle.Text = memory.Title; StoryBody.Text = Named(memory.Text) + $"\n\n带回了「{memory.Gift}」，已放进回忆册。";
            Bubble.Text = "新的地方再好，也要回来讲给你听。";
            if (!wasFish) WelcomeHome();
        }
    }
    private void Tab_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _changingPage || e.Source != GameTabs) return;
        var page = GameTabs.SelectedIndex;
        if (page is 1 or 2 or 4) { OpenLibrary(page); return; }
        if (_libraryOpen) {
            CloseLibrary();
            if (_sceneMode) LeaveScenes_Click(this, new RoutedEventArgs());
            _changingPage = true; GameTabs.SelectedIndex = page; _changingPage = false;
        }
        Refresh();
    }
    private void Refresh()
    {
        var data = _game.Data;
        ProgressText.Text = $"回忆 {data.Memories.Count}/14  ·  羁绊 {data.Bond}";
        Decoration.Text = string.Join("  ·  ", data.Placements.Select((gift, i) => $"{SlotNames[i]}：{(gift.Length == 0 ? "空着" : gift)}"));
        RenderProps();
        PetButton.IsEnabled = SnackButton.IsEnabled = !_game.IsAway && !_game.BellActive && !_game.VisitActive;
        BoxButton.IsEnabled = !_game.IsAway;
        CareText.Text = $"出门的勇气  {new string('●', data.Care)}{new string('○', 3 - data.Care)}";
        _showingEvent = _game.Current != null && data.ReturnAt <= DateTimeOffset.UtcNow;
        var story = _replayIndex >= 0 ? StoryGame.Episodes[_replayIndex] : _showingEvent ? _game.Current : null;
        StoryTitle.Text = story?.Title ?? (data.Chapters.Sum() == 9 ? "第一章完 · 这里也是你的家" : "纸箱里的第一张地图");
        StoryBody.Text = story?.Body ?? (data.Chapters.Sum() == 9 ? "鱼店、屋顶和花园，都留下了小强的脚印。它把小东西摆好，最后靠在你身旁。生活里，还会有新的故事。" : _game.IsAway ? "它带着你准备的勇气出门了。你可以整理收藏，或合上窗口等它回来。" : "今天整理旧纸箱时，小强找到了一张巷子地图。和它互动一下，准备一点出门的勇气，再决定去哪里看看。");
        StoryBody.Text = Named((_game.Recollection.Length > 0 ? _game.Recollection + "\n\n" : "") + StoryBody.Text);
        ChoiceA.Visibility = ChoiceB.Visibility = story == null ? Visibility.Collapsed : Visibility.Visible;
        ChoiceA.Content = story?.A; ChoiceB.Content = story?.B;
        PlacesPanel.Children.Clear();
        for (int p = 0; p < 3; p++) {
            var place = p;
            var unlocked = _game.Unlocked(p);
            var button = new Button { Content = $"{StoryGame.Places[p]} · {data.Chapters[p]}/3" + (!unlocked ? "（先结识上一站的朋友）" : ""), IsEnabled = unlocked && data.Chapters[p] < 3 && data.Care > 0 && !_game.IsAway && !_game.BellActive && !_game.VisitActive };
            button.Click += (_, _) => Depart(place); PlacesPanel.Children.Add(button);
        }
        if (GameTabs.SelectedIndex == 1) {
        CollectionPanel.Children.Clear();
        foreach (var gift in StoryGame.Gifts.Concat(StoryGame.RainGifts.Append(StoryGame.VisitGiftName).Append(StoryGame.ShopGift).Where(g => data.Memories.Any(m => m.Gift == g))).OrderByDescending(g => data.Memories.Any(m => m.Gift == g))) {
            bool owned = data.Memories.Any(m => m.Gift == gift);
            var button = new Button { Width = 220, Height = 100, IsEnabled = owned && !(gift == StoryGame.Gifts[9] && _game.BellUnfinished) };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            if (owned) panel.Children.Add(CreateGift(gift, 52));
            panel.Children.Add(new TextBlock { Text = owned ? gift : "尚未发现的纪念物", Width = 120, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            button.Content = panel;
            button.Click += (_, _) => PreviewGift(gift); CollectionPanel.Children.Add(button);
        }
        }
        if (GameTabs.SelectedIndex == 2) {
        _memoryPage = Math.Clamp(_memoryPage, 0, Math.Max(0, data.Memories.Count - 1));
        PreviousMemory.IsEnabled = _memoryPage > 0;
        NextMemory.IsEnabled = _memoryPage + 1 < data.Memories.Count;
        MemoryPageNumber.Text = data.Memories.Count == 0 ? "尚无回忆" : $"{_memoryPage + 1} / {data.Memories.Count}";
        MemoryPanel.Children.Clear();
        if (data.Memories.Count == 0) MemoryPanel.Children.Add(new TextBlock { Text = "第一页还是空的。今天的散步，会成为第一段回忆。", Margin = new Thickness(8) });
        foreach (var memory in data.Memories.AsEnumerable().Reverse().Skip(_memoryPage).Take(1)) {
            MemoryPanel.Children.Add(CreateGift(memory.Gift, 92));
            MemoryPanel.Children.Add(new TextBlock { Text = $"{memory.Title}   ·   {memory.Date.ToLocalTime():MM月dd日}", FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 8) });
            MemoryPanel.Children.Add(new TextBlock { Text = Named(memory.Text) + $"\n纪念物：{memory.Gift}", FontSize = 14, LineHeight = 25, Margin = new Thickness(0, 0, 0, 18) });
            var episode = Array.FindIndex(StoryGame.Episodes, s => s.Gift == memory.Gift);
            if (episode >= 0) {
                var replayScene = new Button { Content = "沿着那天的路重温", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !_game.IsAway && !_game.BellActive && !_game.VisitActive };
                replayScene.Click += (_, _) => ReplayClassic(episode); MemoryPanel.Children.Add(replayScene);
            }
            if (memory.Title == StoryGame.RainTitle) {
                var replay = new Button { Content = "重温雨夜", HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !_game.IsAway && !_game.BellActive };
                replay.Click += (_, _) => ReplayCozy(2); MemoryPanel.Children.Add(replay);
            }
            if (memory.Gift == StoryGame.VisitGiftName) {
                var map = new Button { Content = "看看我们的地图", HorizontalAlignment = HorizontalAlignment.Left };
                map.Click += (_, _) => GameTabs.SelectedIndex = 7; MemoryPanel.Children.Add(map);
            }
            if (memory.Title == StoryGame.BellMemoryTitle) {
                var replayBell = new Button { Content = "重温找铃铛", IsEnabled = !_game.IsAway && !_game.VisitActive, HorizontalAlignment = HorizontalAlignment.Left };
                replayBell.Click += (_, _) => ReplayCozy(1); MemoryPanel.Children.Add(replayBell);
            }
        }
        }
        UpdateCountdown();
        if (GameTabs.SelectedIndex == 4) RefreshHabits();
        if (_libraryOpen) {
            InvitationsToggle.IsChecked = data.Invitations.Enabled;
            RestoreStoryBackup.IsEnabled = _game.CanRestoreUpgradeBackup;
            RefreshLibrary(); return;
        }
        RefreshFollowUp();
        RefreshBell(); RefreshInvitation(); RenderClues();
        RefreshRain();
        RefreshVisit(); RefreshStoryHub();
        RefreshShop();
        RefreshScene();
        RestoreStoryBackup.IsEnabled = _game.CanRestoreUpgradeBackup;
    }
    private void RestoreStoryBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!_game.CanRestoreUpgradeBackup || _routine.Busy || _routine.Completed.Count > 0) { StatusText.Text = "请先暂停故事，并等小强停下来再恢复。"; return; }
        if (MessageBox.Show(this, "恢复到首次使用 0.7 前的备份？之后的剧情进度会回退。当前存档会另存为 before-restore 备份，不删除。", "恢复存档", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        bool restored = false;
        if (!Act(() => restored = _game.RestoreUpgradeBackup()) || !restored) { StatusText.Text = "备份不可用，未恢复存档。"; return; }
        _routine.Clear(); _routine.Completed.Clear(); _shopArrived = -1;
        _syncAudio = true; MuteToggle.IsChecked = _game.Data.Muted; VolumeSlider.Value = _game.Data.Volume; _syncAudio = false;
        _sound?.Stop(); _ambientPurr = false;
        _previewGift = null;
        _cozyStory = 0; _cozyAction = null;
        FollowPetName.IsChecked = string.IsNullOrEmpty(_game.Data.CustomGameTitle);
        CustomGameTitle.Text = _game.Data.CustomGameTitle;
        CustomGameTitle.IsEnabled = FollowPetName.IsChecked != true;
        ApplyGameTitle();
        _classicPlace = _classicReplay = _classicApproach = -1; _classicFreeReplay = false;
        if (_sceneMode) {
            _dialogue.Clear(); _sceneEventKey = ""; _sceneRevisit = -1; _sceneMode = false;
            SceneActors.Children.Remove(PetActor); Stage.Children.Insert(4, PetActor); Canvas.SetTop(PetActor, 177);
        }
        if (_libraryOpen) CloseLibrary();
        SceneShell.Visibility = Visibility.Collapsed; LegacyShell.Visibility = Visibility.Visible;
        ShowHome(); Refresh();
        GameTabs.SelectedIndex = _game.ShopActive ? 8 : _game.VisitActive ? 7 : _game.BellActive ? 5 : 0;
    }
}
