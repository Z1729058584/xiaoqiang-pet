using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private readonly HomeRoutine _routine = new();
    private BitmapImage? _closedScene;
    private bool _ambientPurr, _habitUiSync;
    private string? _visitingGift;
    private HomePhase _observedPhase;
    private (PetState Pose, string Phrase)? _pendingCare;

    private void WindowSpot_Click(object sender, RoutedEventArgs e) { if (_game.VisitActive) TourVisit(0); else if (_game.BellActive) InspectSpot(SearchSpot.Window); else RequestHome(HomeActivity.Window); }
    private void BedSpot_Click(object sender, RoutedEventArgs e) { if (_game.VisitActive) TourVisit(2); else RequestHome(HomeActivity.Bed); }
    private void BoxSpot_Click(object sender, RoutedEventArgs e) { if (_game.VisitActive) TourVisit(1); else if (_game.BellActive) InspectSpot(SearchSpot.Box); else RequestHome(HomeActivity.Box); }
    private void Wake_Click(object sender, RoutedEventArgs e)
    {
        if (_game.ShopActive) { Bubble.Text = "这次串门可以先暂停，再回家休息。"; return; }
        _pendingCare = null;
        _routine.Stop(); _nextWander = _clock.Elapsed.TotalSeconds + 12;
        Bubble.Text = "伸个懒腰，等我下来。";
    }
    private void RequestHome(HomeActivity activity, bool user = true, double? target = null)
    {
        if (_game.VisitActive && activity < HomeActivity.TourWindow) { if (user) Bubble.Text = "朋友还在等我们。先忙别的也可以，把做客暂时搁下就好。"; return; }
        if (_game.IsAway) { if (user) Bubble.Text = "我还在外面，回家再陪你。"; return; }
        if (_game.BellActive && activity < HomeActivity.InspectWindow) { if (user) Bubble.Text = "我们先把铃铛找回来吧。"; return; }
        _pendingCare = null;
        if (_routine.Activity == activity && _routine.Busy) return;
        _replayIndex = -1; _returnHomeAt = 0;
        if (_fish) ShowHome();
        _poseUntil = DateTime.MinValue;
        _routine.Request(activity, user, target);
        _nextWander = _clock.Elapsed.TotalSeconds + 45;
        Bubble.Text = activity switch {
            HomeActivity.Window => "走到窗边，和你看一会儿外面。",
            HomeActivity.Box => "这个纸箱，刚刚好能装下我。",
            HomeActivity.Bed => "有点困了。睡前，再摸一下头好吗？",
            HomeActivity.Cuddle => "我过来一点。今天也想靠着你。",
            HomeActivity.Sniff => "等我仔细闻一闻。",
            HomeActivity.PickBell => "我走近一点，我们把它捡起来。",
            HomeActivity.Tidy => "玩过的小纸团，也要收好。",
            >= HomeActivity.InspectWindow => "先走过去，停稳了再仔细看看。",
            _ => "我们一起看看那件小东西。"
        };
    }

    private void TickHome()
    {
        var now = _clock.Elapsed.TotalSeconds;
        if (_audioDue > 0 && now >= _audioDue) { _audioDue = 0; SaveAudio(); }
        while (_routine.Completed.TryDequeue(out var visit)) {
            if (CompletePersonalCare(visit)) continue;
            if (CompletePersonalHome(visit)) continue;
            if (IsPersonalHome && visit.UserInitiated && visit.Activity is HomeActivity.Bed or HomeActivity.Window)
            {
                var action = visit.Activity == HomeActivity.Bed ? HomeCareAction.Rest : HomeCareAction.WatchWindow;
                if (Act(() => _game.CareAtHome(action, DateTimeOffset.UtcNow))) RefreshWellbeing();
            }
            if (CompleteCozy(visit)) continue;
            CompleteClassic(visit);
            CompleteSceneRevisit(visit);
            CompleteShopVisit(visit);
            CompleteVisitTour(visit);
            CompleteV04Visit(visit);
            HomeHabit? habit = visit.Activity switch {
                HomeActivity.Window => HomeHabit.Window,
                HomeActivity.Bed when visit.BedtimePetted => HomeHabit.Bedtime,
                HomeActivity.Keepsake => HomeHabit.Memories,
                _ => null
            };
            if (habit is { } h && visit.UserInitiated) {
                try { _game.RecordHabit(h, visit.AttendedSeconds, DateTimeOffset.UtcNow); RefreshHabits(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "这次习惯没能保存，请检查存档目录权限。"; }
            }
            _nextWander = now + 12;
            if (IsPersonalHome) { UpdateSceneDialogue(); RefreshSceneHotspots(); }
        }
        var wantsPurr = IsVisible && WindowState != WindowState.Minimized && !_game.Data.Muted && _game.Data.Volume > 0 &&
            !_fish && (_routine.Activity == HomeActivity.Bed && _routine.Phase == HomePhase.Staying || _cozyStory == 2 && _rainResting);
        if (wantsPurr != _ambientPurr) {
            if (wantsPurr) _ambientPurr = _sound?.PlayLooping(SoundCue.Purr, 0.5) == true;
            else { _sound?.StopLooping(); _ambientPurr = false; }
        }
        if (WindowState == WindowState.Minimized || !IsVisible) return;
        if (!_routine.Busy && _pendingCare is { } care) { _pendingCare = null; Care(care.Pose, care.Phrase); }
        if (_returnHomeAt > 0 && now >= _returnHomeAt) {
            _returnHomeAt = 0; ShowHome(); _sound?.Play(SoundCue.Meow);
            WelcomeHome();
        }
        if (_routine.Phase != _observedPhase) {
            _observedPhase = _routine.Phase;
            if (IsPersonalHome) UpdateSceneDialogue();
            if (_routine.Phase == HomePhase.Staying) {
                Bubble.Text = _routine.Activity switch {
                    HomeActivity.Window => "窗外的风，今天也经过了我们的家。",
                    HomeActivity.Bed => "你在就好。我先睡一小会儿。",
                    HomeActivity.Box => "脸很严肃，纸箱很舒服。",
                    HomeActivity.Cuddle => "再忙，也留一小会儿给彼此。",
                    >= HomeActivity.InspectWindow => "仔细看看，再回头告诉你。",
                    _ => "这些小东西，记着我们走过的路。"
                };
                if (_routine.Activity == HomeActivity.Keepsake && _visitingGift is { } gift) RememberGift(gift);
                if (_routine.Activity == HomeActivity.Window) SaySharedMemory(MemoryContext.Window);
                if (_routine.Activity == HomeActivity.Cuddle) _sound?.Play(SoundCue.Purr);
            }
        }
        if (_sceneMode || _routine.Busy || now < _nextWander || _returnHomeAt > 0 || DateTime.Now <= _poseUntil || _replayIndex >= 0 || _game.BellActive || _game.VisitActive || _game.ShopActive || _game.Data.Invitations.Pending != null || ShowingRain) return;
        _nextWander = now + 16;
        if (_fish) { _target = _x > 400 ? 235 : 510; return; }
        if (_game.IsAway) return;
        var counts = _game.Data.Habits.Counts;
        var favorites = Enumerable.Range(0, 3).Where(i => counts[i] >= 3).ToArray();
        var choice = favorites.Length > 0 && Random.Shared.NextDouble() < 0.7 ? favorites[Random.Shared.Next(favorites.Length)] : -1;
        if (choice == 0) RequestHome(HomeActivity.Window, false);
        else if (choice == 1) RequestHome(HomeActivity.Cuddle, false);
        else if (choice == 2 && _game.Data.Placements.FirstOrDefault(g => g.Length > 0) is { } gift) VisitGift(gift, false);
        else _target = _x > 500 ? 220 : 660;
    }

    private void SaveAudio()
    {
        try { _game.SetAudio(MuteToggle.IsChecked == true, VolumeSlider.Value); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _syncAudio = true; MuteToggle.IsChecked = _game.Data.Muted; VolumeSlider.Value = _game.Data.Volume; _syncAudio = false;
            StatusText.Text = "音量未能保存，已恢复原设置。";
        }
        _sound?.StopLooping(); _ambientPurr = false;
    }

    private void VisitGift(string gift, bool user)
    {
        if (_game.IsAway) { Bubble.Text = "它还没回来，先把纪念物放好吧。"; return; }
        if (_game.BellActive) return;
        _visitingGift = gift;
        var slot = Array.IndexOf(_game.Data.Placements, gift);
        RequestHome(HomeActivity.Keepsake, user, new double[] { 100, 435, 820 }[Math.Clamp(slot, 0, 2)]);
    }

    private void RefreshHabits()
    {
        _habitUiSync = true; LearningToggle.IsChecked = _game.Data.Habits.Enabled; _habitUiSync = false;
        HabitsPanel.Children.Clear();
        for (var i = 0; i < 3; i++) {
            HabitsPanel.Children.Add(new TextBlock { Text = $"{StoryGame.HabitNames[i]}  ·  {_game.Data.Habits.Counts[i]}/12", Margin = new Thickness(0, 18, 0, 6), FontSize = 17, FontWeight = FontWeights.Bold });
            HabitsPanel.Children.Add(new TextBlock { Text = _game.HabitDescription(i), Margin = new Thickness(0, 0, 0, 10), FontSize = 14 });
            HabitsPanel.Children.Add(new ProgressBar { Minimum = 0, Maximum = 12, Value = _game.Data.Habits.Counts[i], Height = 6, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 125, 120)), HorizontalAlignment = HorizontalAlignment.Stretch });
        }
    }
    private void Learning_Click(object sender, RoutedEventArgs e)
    {
        if (!_habitUiSync) Act(() => _game.SetLearning(LearningToggle.IsChecked == true));
        RefreshHabits();
    }
    private void ResetHabits_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "只重置共同习惯，剧情和收藏会保留。确定重新培养吗？", "重新培养习惯", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) {
            if (Act(_game.ResetHabits)) {
                _routine.Stop(); _routine.ForgetLearning(); _pendingCare = null;
            }
        }
    }

    private void RefreshFollowUp()
    {
        var data = _game.Data.FollowUp;
        FollowStart.Visibility = data.Started ? Visibility.Collapsed : Visibility.Visible;
        FollowStart.IsEnabled = _game.CanStartFollowUp;
        var page = _game.FollowUpPage;
        FollowTitle.Text = data.Started ? page.Title : "一件新的小事";
        FollowBody.Text = Named(data.Started ? page.Text : _game.Data.Chapters[0] < 3 ? "先完成鱼店的三段故事。认识了老板，才会发现今天少了熟悉的声音。" : "鱼店的门，今天没有按时打开。准备一点出门的勇气，再去看看老板吧。");
        FollowChoices.Children.Clear();
        if (data.Started && data.Step < 3) {
            var expected = data.Step;
            for (var i = 0; i < 2; i++) {
                var first = i == 0;
                var button = new Button { Content = first ? page.A : page.B };
                button.Click += (_, _) => {
                    if (!Act(() => _game.ChooseFollowUp(expected, first, DateTimeOffset.UtcNow))) return;
                    if (_game.Data.FollowUp.Step == 3) { ShowHome(); _sound?.Play(SoundCue.Meow); Bubble.Text = "铃铛轻轻响了一下。我回家了。"; }
                    else { ShowFish(); _target = first ? 540 : 220; }
                };
                FollowChoices.Children.Add(button);
            }
        }
    }
    private void FollowStart_Click(object sender, RoutedEventArgs e)
    {
        if (!Act(_game.StartFollowUp) || !_game.Data.FollowUp.Started) return;
        _replayIndex = -1; _returnHomeAt = 0; ShowFish();
        Bubble.Text = "今天的门怎么还没有开？";
    }
}
