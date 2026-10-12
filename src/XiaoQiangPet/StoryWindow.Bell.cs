using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private bool _v04UiSync;
    private double _nextInvitePoll = 12;
    private string _bellMessage = "";
    private RotateTransform? _bellRotation;
    private double _bellSwingStart = -100;
    private readonly RotateTransform _inspectLean = new();

    private bool CanInvite => !_sceneMode && !_fish && !_game.IsAway && !_game.BellActive && !_routine.Busy && Math.Abs(_speed) < 3 &&
        _pendingCare == null && _returnHomeAt == 0 && DateTime.Now > _poseUntil && _replayIndex < 0 && !_game.VisitActive && GameTabs.SelectedIndex is not (3 or 6 or 7);

    private void TickV04()
    {
        if (_clock.Elapsed.TotalSeconds < _nextInvitePoll) return;
        _nextInvitePoll = _clock.Elapsed.TotalSeconds + 2;
        var now = DateTimeOffset.UtcNow;
        try {
            if (_game.Data.Invitations.Pending != null && _game.Data.Invitations.ExpiresAt <= now) _game.DismissInvitation(now);
            if (IsVisible && WindowState != WindowState.Minimized) {
                var offered = _game.OfferInvitation(now, CanInvite);
                if (offered) {
                    var kind = _game.Data.Invitations.Pending;
                    _target = kind == InvitationKind.Window ? 145 : kind == InvitationKind.Keepsake ? 435 : 390;
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "邀请状态暂时无法保存，稍后再试。"; _nextInvitePoll += 15; }
        RefreshInvitation();
        RenderLight();
    }
    private void RefreshInvitation()
    {
        var pending = _game.Data.Invitations.Pending;
        var available = pending != null && !_fish && !_game.IsAway && !_game.BellActive && _replayIndex < 0 && !_routine.Busy && GameTabs.SelectedIndex is not (3 or 6);
        InviteBar.Visibility = available ? Visibility.Visible : Visibility.Hidden;
        InviteText.Text = pending switch {
            InvitationKind.Window => $"{_profile.Name}回头看你：一起看看窗外吗？",
            InvitationKind.Keepsake => $"{_profile.Name}惦记着那件纪念物，想和你再看一眼。",
            InvitationKind.Bedtime => $"{_profile.Name}靠近你：睡前，能陪我一会儿吗？",
            InvitationKind.Bell => $"{_profile.Name}看了看铃铛的位置：今天一起找点小线索吧。",
            _ => ""
        };
        _v04UiSync = true; InvitationsToggle.IsChecked = _game.Data.Invitations.Enabled; _v04UiSync = false;
    }
    private void AcceptInvite_Click(object sender, RoutedEventArgs e)
    {
        if (_routine.Busy || _fish || _game.IsAway || _game.BellActive || _replayIndex >= 0) return;
        InvitationKind? kind = null;
        if (!Act(() => kind = _game.AcceptInvitation(DateTimeOffset.UtcNow))) return;
        if (kind == InvitationKind.Bell) BeginBellScene();
        else if (kind == InvitationKind.Window) RequestHome(HomeActivity.Window);
        else if (kind == InvitationKind.Bedtime) RequestHome(HomeActivity.Bed);
        else if (kind == InvitationKind.Keepsake && _game.Data.Memories.LastOrDefault() is { } memory) VisitGift(memory.Gift, true);
    }
    private void DismissInvite_Click(object sender, RoutedEventArgs e) => Act(() => _game.DismissInvitation(DateTimeOffset.UtcNow));
    private void Invitations_Changed(object sender, RoutedEventArgs e)
    {
        if (!_v04UiSync) Act(() => _game.EnableInvitations(InvitationsToggle.IsChecked == true));
        RefreshInvitation();
    }
    private void Light_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _v04UiSync || LightPicker.SelectedIndex < 0) return;
        Act(() => _game.SetLight((RoomLight)LightPicker.SelectedIndex));
        _v04UiSync = true; LightPicker.SelectedIndex = (int)_game.Data.Room.Light; _v04UiSync = false;
        RenderLight();
    }
    private void RenderLight()
    {
        var night = _game.Data.Room.Light == RoomLight.Night || _game.Data.Room.Light == RoomLight.Automatic && (DateTime.Now.Hour >= 19 || DateTime.Now.Hour < 7);
        NightShade.Opacity = !_fish && (night || ShowingRain) ? 0.34 : 0;
    }
    private void BellStart_Click(object sender, RoutedEventArgs e)
    {
        if (!_game.CanStartBell || !Act(_game.StartBellSearch)) return;
        BeginBellScene();
    }
    private void BeginBellScene()
    {
        _routine.Clear(); _pendingCare = null; _replayIndex = -1; _returnHomeAt = 0;
        ShowHome(); GameTabs.SelectedIndex = 5;
        _bellMessage = "刚才还在这里的铃铛不见了。小强看看纸箱，又看看沙发：它一定没有走远。";
        RefreshBell(); RenderClues(); RenderProps();
    }
    private void SofaSpot_Click(object sender, RoutedEventArgs e) => InspectSpot(SearchSpot.Sofa);
    private void BellPause_Click(object sender, RoutedEventArgs e)
    {
        if (_game.BellActive) {
            if (!Act(_game.PauseBellSearch)) return;
            _routine.Stop(); _routine.Completed.Clear(); _pendingCare = null;
            _bellMessage = ""; Bubble.Text = "线索都记下了。先忙别的，等你回来再一起找。";
        } else if (!_game.IsAway && !_routine.Busy && _routine.Completed.Count == 0) {
            if (!Act(_game.ResumeBellSearch) || !_game.BellActive) return;
            _bellMessage = _game.BellHint; ShowHome(); Bubble.Text = "我们接着找，之前的线索都还在。";
        }
        Refresh();
    }
    private void InspectSpot(SearchSpot spot)
    {
        if (!_game.BellActive || _game.Data.BellSearch.Found || _routine.Busy || _routine.Completed.Count > 0) return;
        var activity = spot switch { SearchSpot.Window => HomeActivity.InspectWindow, SearchSpot.Box => HomeActivity.InspectBox, _ => HomeActivity.InspectSofa };
        RequestHome(activity, true, new double[] { 75, 535, 735 }[(int)spot]);
        _bellMessage = $"{_profile.Name}正在走向{StoryGame.SearchSpotNames[(int)spot]}，准备仔细看看。";
        GameTabs.SelectedIndex = 5; RefreshBell();
    }
    private void BellSniff_Click(object sender, RoutedEventArgs e)
    {
        if (_game.BellActive && !_game.Data.BellSearch.Found && !_routine.Busy && _routine.Completed.Count == 0) RequestHome(HomeActivity.Sniff, true, _x);
    }
    private void BellPick_Click(object sender, RoutedEventArgs e)
    {
        if (_game.BellActive && _game.Data.BellSearch.Revealed && !_game.Data.BellSearch.Found && !_routine.Busy && _routine.Completed.Count == 0) RequestHome(HomeActivity.PickBell, true, 765);
    }
    private void CompleteV04Visit(HomeVisit visit)
    {
        if (visit.Activity == HomeActivity.Box && visit.AttendedSeconds >= 4) {
            try { _game.SetPaper(true); RenderClues(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = "纸团状态未能保存。"; }
        }
        if (visit.Activity < HomeActivity.InspectWindow || visit.AttendedSeconds < 2.4) return;
        try {
            if (visit.Activity == HomeActivity.Tidy) { _game.SetPaper(false); RenderClues(); return; }
            if (!_game.BellActive) return;
            if (visit.Activity == HomeActivity.Sniff) _bellMessage = _game.BellHint;
            else if (visit.Activity == HomeActivity.PickBell) { _game.PickUpBell(); _bellMessage = _game.BellHint; }
            else {
                var spot = visit.Activity == HomeActivity.InspectWindow ? SearchSpot.Window : visit.Activity == HomeActivity.InspectBox ? SearchSpot.Box : SearchSpot.Sofa;
                _bellMessage = _game.InspectBell(spot);
            }
            Bubble.Text = _bellMessage;
            RefreshBell(); RenderClues();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _bellMessage = "线索没能保存，请检查存档目录后再查看一次。"; RefreshBell(); }
    }
    private void RefreshBell()
    {
        var bell = _game.Data.BellSearch;
        BellTitle.Text = bell.Completed ? "铃铛去哪了 · 一起找回的声音" : "铃铛去哪了";
        BellBody.Text = bell.Completed ? Named(_game.Data.Memories.LastOrDefault(m => m.Title == StoryGame.BellMemoryTitle)?.Text ?? "铃铛已经找回来了。")
            : _game.BellActive ? _bellMessage.Length > 0 ? _bellMessage : _game.BellHint
            : _game.BellUnfinished ? "找物暂时搁下了，已经发现的线索都还在。" : _game.CanStartBell ? "小强记得那枚归家铃铛。今天，我们一起留意小窝里不起眼的线索。" : "先完成《老板没来开门的那天》，把归家铃铛带回家。";
        BellPause.Visibility = _game.BellUnfinished ? Visibility.Visible : Visibility.Collapsed;
        BellPause.Content = _game.BellActive ? "先休息一下" : "继续找铃铛";
        BellStart.Visibility = bell.Started ? Visibility.Collapsed : Visibility.Visible; BellStart.IsEnabled = _game.CanStartBell;
        BellSniff.Visibility = _game.BellActive && !bell.Found ? Visibility.Visible : Visibility.Collapsed;
        BellPick.Visibility = _game.BellActive && bell.Revealed && !bell.Found ? Visibility.Visible : Visibility.Collapsed;
        SofaHotspot.Visibility = !_fish && _game.BellActive && !bell.Found ? Visibility.Visible : Visibility.Collapsed;
        BedHotspot.IsEnabled = !_game.BellActive;
        WindowHotspot.ToolTip = _game.BellActive ? "查看窗台" : "一起看窗外";
        BoxSpot.ToolTip = _game.BellActive ? "查看纸箱" : "钻进纸箱";
        AutomationProperties.SetName(WindowHotspot, WindowHotspot.ToolTip.ToString());
        AutomationProperties.SetName(BoxSpot, BoxSpot.ToolTip.ToString());
        ClueJournal.Children.Clear(); BellHangChoices.Children.Clear();
        if (_game.BellActive) {
            foreach (var spot in Enum.GetValues<SearchSpot>()) {
                var button = new Button { Content = $"{StoryGame.SearchSpotNames[(int)spot]} · {(bell.Checked[(int)spot] ? "已查看" : "未查看")}", IsEnabled = !bell.Found };
                button.Click += (_, _) => InspectSpot(spot); ClueJournal.Children.Add(button);
            }
            if (bell.Found) for (var i = 0; i < 3; i++) {
                var slot = i;
                var button = new Button { Content = $"挂在{SlotNames[i]}", ToolTip = string.IsNullOrEmpty(_game.Data.Placements[i]) ? "这里空着" : $"原来的{_game.Data.Placements[i]}会收回收藏" };
                button.Click += (_, _) => {
                    if (Act(() => _game.FinishBellSearch(slot, DateTimeOffset.UtcNow))) {
                        _routine.Stop(); _bellSwingStart = _clock.Elapsed.TotalSeconds; _nextWander = _clock.Elapsed.TotalSeconds + 10;
                        Bubble.Text = "挂好了。听，它又有声音了。"; RenderProps(); RenderClues();
                    }
                };
                BellHangChoices.Children.Add(button);
            }
        }
    }
    private void UpdateBellActivity()
    {
        var busy = _routine.Busy || _routine.Completed.Count > 0;
        BellPause.IsEnabled = !_game.IsAway && !_game.VisitActive && (_game.BellActive || !busy);
        BellActivity.Text = !_game.BellActive ? "" : _routine.Phase switch {
            HomePhase.Approaching => "走近中…", HomePhase.Entering => "停稳脚步…",
            HomePhase.Staying => "仔细查看中…", HomePhase.Leaving => "查看结束，正在回身…", _ => ""
        };
        BellSniff.IsEnabled = BellPick.IsEnabled = !busy;
        foreach (var button in ClueJournal.Children.OfType<Button>()) button.IsEnabled = !busy && !_game.Data.BellSearch.Found;
    }
    private void RenderClues()
    {
        ClueLayer.Children.Clear(); if (_fish) return;
        void Put(FrameworkElement item, double x, double y) { Canvas.SetLeft(item, x); Canvas.SetTop(item, y); ClueLayer.Children.Add(item); }
        if (_game.Data.Room.PaperOnFloor) {
            var paper = new Polygon { Points = new PointCollection { new(0,12), new(14,0), new(30,6), new(35,20), new(21,29), new(4,23) }, Fill = Brushes.WhiteSmoke, Stroke = Brushes.Gray, StrokeThickness = 1, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "收好纸团" };
            paper.MouseLeftButtonDown += (_, _) => RequestHome(HomeActivity.Tidy, true, 625);
            Put(paper, 697, 321);
        }
        if (!_game.BellActive || _game.Data.BellSearch.Found) return;
        Put(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,9 Q13,-4 26,0 Q20,19 0,9 M0,9 L22,3"), Fill = Brushes.OliveDrab, Stroke = Brushes.DarkOliveGreen, StrokeThickness = 1, IsHitTestVisible = false }, 150, 224);
        Put(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 C12,15 25,-8 36,3 S50,15 57,1"), Stroke = Brushes.IndianRed, StrokeThickness = 3, IsHitTestVisible = false }, 702, 320);
        if (_game.Data.BellSearch.Revealed) {
            var bell = CreateGift(StoryGame.Gifts[9], 36);
            bell.ToolTip = "拾起铃铛"; bell.Cursor = System.Windows.Input.Cursors.Hand;
            bell.MouseLeftButtonDown += BellPick_Click;
            Put(bell, 839, 302);
        }
    }
    private void RenderV04(double now, double dt)
    {
        var resting = !_fish && _routine.Activity == HomeActivity.Bed && _routine.Phase == HomePhase.Staying;
        BedDent.Opacity += Math.Clamp((resting ? 0.8 : 0) - BedDent.Opacity, -dt * 0.5, dt * 2);
        if (_bellRotation != null) {
            var age = now - _bellSwingStart;
            _bellRotation.Angle = age is >= 0 and < 4 ? Math.Sin(age * 10) * 12 * Math.Exp(-age) : 0;
        }
        var inspect = _routine.Activity >= HomeActivity.InspectWindow && _routine.Phase == HomePhase.Staying;
        var t = _routine.AttendedSeconds;
        var desired = inspect ? -5 * Math.Sin(Math.Min(1, t / 2.6) * Math.PI) : 0;
        _inspectLean.Angle += (desired - _inspectLean.Angle) * Math.Min(1, dt * 12);
    }
}
