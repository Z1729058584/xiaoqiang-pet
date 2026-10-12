using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private int _shopArrived = -1;
    private double _shopAttended;
    private double _shopSuggestAt;
    private string _shopFeedback = "";

    private void OpenShopScene()
    {
        _routine.Clear(); _routine.Completed.Clear(); _pendingCare = null;
        _returnHomeAt = 0; _replayIndex = _rainReplayStep = -1;
        _poseUntil = DateTime.MinValue; _shopArrived = -1; _shopAttended = 0;
        ShowFish(); _target = _x;
        _shopSuggestAt = _clock.Elapsed.TotalSeconds + 5;
    }
    private void RefreshShop()
    {
        var s = _game.Data.Shop;
        ShopHeading.Text = s.Step == 4 ? "街角小店 · 带回家的午后" : new[] { "一 · 带上一点安心", "二 · 街角小店", "三 · 留一段共同的时间", "四 · 带回今天的回忆" }[Math.Clamp(s.Step, 0, 3)];
        ShopBody.Text = Named(!s.Started ? "今天不让小强独自出门。带上一件小东西，陪它去街角的鱼店坐坐。" : s.Paused ? "这次串门先停在这里。带来的东西和已经发生的小事都记下了，准备好再继续。" : s.Step switch {
            0 => _game.ShopGreeting + "\n带哪一件小东西出门？",
            1 => _shopArrived >= 0 ? _game.ShopSpotText(_shopArrived) : _shopFeedback.Length > 0 ? _shopFeedback : _game.ShopGreeting,
            2 => "三个角落都变得熟悉了。老板开始收拾纸袋，孩子还想和你们一起看画本。今天剩下的时间，想怎么一起度过？",
            3 => _game.ShopEnding,
            _ => _game.Data.Memories.FirstOrDefault(m => m.Gift == StoryGame.ShopGift)?.Text ?? _game.ShopEnding
        });
        ShopActions.Children.Clear();
        void Add(string label, Action action, bool enabled = true)
        {
            var button = new Button { Content = label, IsEnabled = enabled };
            button.Click += (_, _) => action(); ShopActions.Children.Add(button);
        }
        if (!s.Started) Add("一起去串门", () => {
            if (!Act(_game.StartShop) || !_game.ShopActive) return;
            OpenShopScene(); Refresh();
        }, _game.CanStartShop);
        else if (s.Paused && _game.ShopUnfinished) Add("继续这次串门", () => {
            if (!Act(_game.ResumeShop) || !_game.ShopActive) return;
            OpenShopScene(); Refresh();
        }, _game.CanResumeShop && !_routine.Busy && _routine.Completed.Count == 0);
        else if (_game.ShopActive) {
            if (s.Step == 0) {
                foreach (var item in Enum.GetValues<ShopItem>()) {
                    var choice = new RadioButton { Content = StoryGame.ShopItemNames[(int)item], GroupName = "ShopBag", IsChecked = s.Item == item, Margin = new Thickness(0, 10, 20, 10) };
                    choice.Click += (_, _) => Act(() => _game.SelectShopItem(item)); ShopActions.Children.Add(choice);
                }
                Add("出发", () => { if (Act(() => _game.EnterShop())) { _shopSuggestAt = _clock.Elapsed.TotalSeconds + 5; Refresh(); } }, s.Item != null);
            } else if (s.Step == 1) {
                for (var i = 0; i < 3; i++) {
                    var spot = i;
                    Add(StoryGame.ShopSpots[i] + (s.Responses[i] != null ? " · 已看过" : ""), () => ApproachShop(spot), s.Pending < 0 && s.Responses[i] == null && !_routine.Busy);
                }
                if (_shopArrived >= 0) foreach (var response in Enum.GetValues<ShopResponse>()) {
                    Add(response == ShopResponse.Wait ? "陪它慢慢适应" : "轻声鼓励它", () => {
                        bool changed = false;
                        if (!Act(() => changed = _game.RespondShop(_shopArrived, response, _shopAttended)) || !changed) return;
                        _shopFeedback = response == ShopResponse.Wait ? "你没有催。小强闻了闻，终于自己向前迈了一步。" : "你蹲下来轻声叫它。小强回头看见你，放心地凑近了一点。";
                        _shopArrived = -1; _shopAttended = 0;
                        _shopSuggestAt = _clock.Elapsed.TotalSeconds + 6;
                        Bubble.Text = Named(_shopFeedback); Refresh();
                    });
                }
            } else if (s.Step == 2) {
                Add("陪老板整理纸袋", () => Act(() => _game.ChooseShopEnding(true)));
                Add("陪孩子看完画本", () => Act(() => _game.ChooseShopEnding(false)));
            } else if (s.Step == 3) Add("带着相框回家", () => {
                bool changed = false;
                if (!Act(() => changed = _game.FinishShop(DateTimeOffset.UtcNow)) || !changed) return;
                _routine.Clear(); _routine.Completed.Clear(); ShowHome(); Refresh();
                Bubble.Text = "脸很严肃，今天却交到了更熟悉的朋友。";
            });
            Add("先回家，下次继续", () => {
                if (!Act(_game.PauseShop)) return;
                _routine.Clear(); _routine.Completed.Clear(); _shopArrived = -1;
                ShowHome(); Refresh();
            });
        }
        ShopProgress.Text = s.Step == 4 ? "相框已收入收藏，可以带回小窝摆放。" : s.Started ? $"街角发现 {s.Responses.Count(r => r != null)}/3" : "";
        if (_game.ShopActive) {
            if (!_fish) OpenShopScene();
            SceneImage.Source = _fishScene;
            HomeTitle.Text = "街角小店 · 和你一起串门";
            BoxButton.IsEnabled = false;
        }
    }
    private void ApproachShop(int spot)
    {
        if (_routine.Busy || _routine.Completed.Count > 0 || _sceneMode && _dialogue.IsOpen) return;
        bool changed = false;
        if (!Act(() => changed = _game.BeginShopSpot(spot)) || !changed) return;
        _shopArrived = -1; _poseUntil = DateTime.MinValue;
        _routine.Request((HomeActivity)((int)HomeActivity.ShopDoor + spot), true, _sceneMode ? new double[] { 220, 350, 500 }[spot] : new double[] { 115, 475, 795 }[spot]);
        Bubble.Text = Named($"小强走向{StoryGame.ShopSpots[spot]}，你陪它慢慢过去。");
        RefreshShop();
    }
    private void CompleteShopVisit(HomeVisit visit)
    {
        if (!_game.ShopActive || visit.Activity < HomeActivity.ShopDoor || visit.Activity > HomeActivity.ShopDrawing || visit.AttendedSeconds < 2.4) return;
        var spot = (int)visit.Activity - (int)HomeActivity.ShopDoor;
        if (_game.Data.Shop.Pending != spot) return;
        _shopArrived = spot; _shopAttended = visit.AttendedSeconds;
        Bubble.Text = "它停下来看看你。我们不着急。"; RefreshShop();
        if (_sceneMode) { RefreshScene(); SyncSceneStory(); }
    }
    private void TickShop()
    {
        if (!_game.ShopActive || WindowState == WindowState.Minimized || !IsVisible) return;
        if (_sceneMode && (_dialogue.IsOpen || _sceneRoom == 0 || SceneBagPanel.Visibility == Visibility.Visible)) return;
        var s = _game.Data.Shop;
        if (s.Step != 1) return;
        if (s.Pending >= 0) {
            ShopProgress.Text = _shopArrived >= 0 ? "它在等你的回应。" : "正在走近并观察 · " + StoryGame.ShopSpots[s.Pending];
            return;
        }
        if (_clock.Elapsed.TotalSeconds < _shopSuggestAt || _routine.Busy || _routine.Completed.Count > 0) return;
        var next = _sceneMode ? _game.Data.Shop.Responses[_sceneRoom - 1] == null ? _sceneRoom - 1 : -1 : _game.SuggestedShopSpot;
        if (next < 0) return;
        _shopSuggestAt = _clock.Elapsed.TotalSeconds + 8;
        _shopFeedback = $"它先看向{StoryGame.ShopSpots[next]}。" + (s.Favorite == 0 ? "平时一起看窗外的习惯，让它先注意到门边的动静。" : s.Favorite == 1 ? "它喜欢有依靠的角落，先靠近了柜台。" : "它记得一起看收藏的时光，对画本格外好奇。");
        ApproachShop(next);
    }
}
