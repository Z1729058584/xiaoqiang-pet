using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private int _rainReplayStep = -1;
    private RainChoice? _rainReplayChoice;
    private readonly List<TranslateTransform> _rainDrops = [];
    private bool ShowingRain => !_fish && !_game.IsAway && !_game.BellActive && GameTabs.SelectedIndex == 6 &&
        (_rainReplayStep >= 0 || _game.Data.Rain.Started && !_game.RainCompleted);

    private void StartRainReplay()
    {
        ReplayCozy(2);
    }
    private void RefreshRain()
    {
        var rain = _game.Data.Rain;
        var replay = _rainReplayStep >= 0;
        var step = replay ? _rainReplayStep : rain.Step;
        var choice = replay ? _rainReplayChoice : rain.Choice;
        var page = StoryGame.RainPageAt(step, choice);
        RainHeading.Text = (replay ? "重温 · " : "") + (rain.Started || replay ? page.Title : StoryGame.RainTitle);
        RainBody.Text = Named(rain.Started || replay ? page.Text : _game.Data.Chapters[0] < 1
            ? "先去鱼店认识老板。一个下雨的傍晚，小强会带回一张纸条。" : "一个下雨的傍晚，小强从鱼店回来。你留着灯，等它讲今天的事。");
        RainTrace.Text = _game.RainCompleted ? "那晚留下的纪念物：" + StoryGame.RainGifts[(int)rain.Choice!.Value] : "";
        RainActions.Children.Clear();
        var available = !_game.IsAway && !_game.BellActive && !_game.VisitActive;
        void Add(string label, Action action, bool enabled = true)
        {
            var button = new Button { Content = label, IsEnabled = enabled && available };
            button.Click += (_, _) => action(); RainActions.Children.Add(button);
        }
        void Advance(RainChoice? selected = null)
        {
            if (_game.IsAway || _game.BellActive || _game.VisitActive) return;
            if (replay) {
                if (_rainReplayStep != step) return;
                if (step == 1) _rainReplayChoice = selected;
                _rainReplayStep++; RefreshRain(); RenderLight();
            } else {
                var advanced = false;
                if (!Act(() => advanced = _game.AdvanceRain(step, selected, DateTimeOffset.UtcNow)) || !advanced) return;
                if (_game.RainCompleted) {
                    Bubble.Text = "那晚的小事，我记住了。";
                    if (rain.Choice == RainChoice.Care) RequestHome(HomeActivity.Cuddle);
                    else if (rain.Choice == RainChoice.Company) RequestHome(HomeActivity.Window);
                    else VisitGift(StoryGame.RainGifts[1], true);
                }
            }
        }
        if (rain.SceneVersion >= 1 && !replay) Add(_game.RainCompleted ? "回到雨夜小窝" : "继续雨夜故事", () => StartCozy(2));
        else if (!rain.Started && !replay) Add("打开门，接它回家", () => {
            if (!Act(_game.StartRain) || !_game.Data.Rain.Started) return;
            _routine.Stop(); _replayIndex = -1; _returnHomeAt = 0; ShowHome(); RefreshRain(); RenderLight();
            Bubble.Text = "我回来了。看到灯，就知道你在。";
        }, _game.CanStartRain);
        else if (step == 0) Add("走到它身边", () => Advance());
        else if (step == 1) foreach (var selected in Enum.GetValues<RainChoice>()) Add(StoryGame.RainChoiceNames[(int)selected], () => Advance(selected));
        else if (step == 2) Add(replay ? "看看这段尾声" : "把这一晚记下来", () => Advance());
        else if (!replay) Add("重温雨夜", StartRainReplay);
        if (replay) Add("结束重温", () => { _rainReplayStep = -1; RefreshRain(); RenderLight(); });
        if (_game.IsAway || _game.BellActive) RainTrace.Text = "等这次探索告一段落，再接着讲雨夜的故事。";
        RainLayer.Visibility = ShowingRain ? Visibility.Visible : Visibility.Collapsed;
        if (_rainDrops.Count == 0) for (var i = 0; i < 14; i++) {
            var transform = new TranslateTransform();
            var drop = new Line { X1 = i * 13, X2 = i * 13 - 4, Y1 = 0, Y2 = 15, Stroke = Brushes.LightSteelBlue, StrokeThickness = 1.3, Opacity = 0.65, RenderTransform = transform };
            RainLayer.Children.Add(drop); _rainDrops.Add(transform);
        }
        RenderLight();
    }
    private void RenderRain(double now)
    {
        if (!ShowingRain) { RainLayer.Visibility = Visibility.Collapsed; return; }
        RainLayer.Visibility = Visibility.Visible;
        for (var i = 0; i < _rainDrops.Count; i++) _rainDrops[i].Y = (now * 90 + i * 29) % 210 - 20;
    }
    private bool SaySharedMemory(MemoryContext context)
    {
        try {
            var line = _game.RecallSharedMemory(context, DateTimeOffset.UtcNow);
            if (line.Length == 0) return false;
            Bubble.Text = Named(line); return true;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            StatusText.Text = "这次共同记忆未能保存，稍后再试。"; return false;
        }
    }
    private void WelcomeHome()
    {
        Bubble.Text = "我回来了。今天的事，慢慢讲给你听。";
        if (!SaySharedMemory(MemoryContext.Homecoming)) return;
        if (_game.Data.Rain.Choice == RainChoice.Care) {
            var phrase = Bubble.Text;
            RequestHome(HomeActivity.Cuddle, false); Bubble.Text = phrase;
        }
    }
}
