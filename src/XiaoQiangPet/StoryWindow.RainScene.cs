using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private RainStorySave _rainSceneLocal = new();
    private RainStorySave RainSceneData => _cozyReplay ? _rainSceneLocal : _game.Data.Rain;
    private RainChoice? _rainActivity;
    private int _rainReadPage;
    private string? _rainPending;
    private double _rainElapsed, _rainLastTick;
    private bool _rainResting;
    private bool RainAnimating => _rainPending != null;
    private readonly List<TranslateTransform> _sceneDrops = [];
    private readonly Image _rainTowel = new() { Width = 95, Height = 105, Visibility = Visibility.Collapsed };
    private readonly Image _rainCarriedLetter = new() { Width = 48, Height = 40, Visibility = Visibility.Collapsed };
    private double _rainLetterDropAt, _rainLetterDropX;
    private readonly Image _rainLetter = new() { Width = 250, Height = 270, Visibility = Visibility.Collapsed };
    private readonly TextBlock _rainLetterText = new() { Width = 152, FontSize = 16, LineHeight = 24, Foreground = Brushes.DarkSlateGray, Visibility = Visibility.Collapsed };
    private readonly Image _rainDoor = new() { Width = 101, Height = 265, Stretch = Stretch.Fill };
    private readonly ScaleTransform _rainDoorScale = new(1, 1);
    private readonly TranslateTransform _towelMove = new();
    private readonly ScaleTransform _letterFold = new(1, 1, 125, 135);
    private readonly BitmapSource[] _rainProps = new BitmapSource[4];
    private readonly BitmapSource[] _rainDoors = new BitmapSource[2];
    private readonly TextBlock _rainProgress = new() { Foreground = Brushes.White, FontSize = 16, Background = Brushes.DarkSlateGray, Padding = new Thickness(8, 4, 8, 4) };

    private void InitializeRainScene()
    {
        var atlas = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/rain-props-v12.png"));
        atlas.Freeze();
        var size = atlas.PixelWidth / 2;
        for (var i = 0; i < 4; i++) {
            var crop = new CroppedBitmap(atlas, new Int32Rect(i % 2 * size, i / 2 * size, size, size));
            crop.Freeze(); _rainProps[i] = crop;
        }
        for (var i = 0; i < 2; i++) {
            var art = i == 0 ? _cozyUnlitArt! : _cozyRainArt!;
            var crop = new CroppedBitmap(art, new Int32Rect((int)(947 * art.PixelWidth / 1056.0), (int)(95 * art.PixelHeight / 594.0),
                (int)(101 * art.PixelWidth / 1056.0), (int)(265 * art.PixelHeight / 594.0)));
            crop.Freeze(); _rainDoors[i] = crop;
        }
        RainWeather.Clip = new RectangleGeometry(new Rect(85, 0, 245, 228));
        for (var i = 0; i < 28; i++) {
            var move = new TranslateTransform();
            RainWeather.Children.Add(new Line { X1 = 85 + i * 9, X2 = 81 + i * 9, Y1 = 0, Y2 = 18,
                Stroke = Brushes.LightSteelBlue, StrokeThickness = 1.1, Opacity = 0.48, RenderTransform = move });
            _sceneDrops.Add(move);
        }
        var recess = new Rectangle { Width = 101, Height = 265, Fill = new SolidColorBrush(Color.FromRgb(24, 42, 54)) };
        Canvas.SetLeft(recess, 947); Canvas.SetTop(recess, 95); RainDoorLayer.Children.Add(recess);
        _rainDoor.RenderTransform = _rainDoorScale;
        Canvas.SetLeft(_rainDoor, 947); Canvas.SetTop(_rainDoor, 95); RainDoorLayer.Children.Add(_rainDoor);
        _rainTowel.Source = _rainProps[0]; _rainTowel.RenderTransform = _towelMove;
        _rainCarriedLetter.Source = _rainProps[1]; RainPropLayer.Children.Add(_rainCarriedLetter);
        _rainLetter.RenderTransform = _letterFold;
        RainPropLayer.Children.Add(_rainTowel); RainPropLayer.Children.Add(_rainLetter);
        RainPropLayer.Children.Add(_rainLetterText); RainPropLayer.Children.Add(_rainProgress);
    }
    private void ResetRainScene()
    {
        CancelRainSceneAnimation();
        _rainSceneLocal = new() { Started = true, SceneVersion = 1, Step = _cozyLiving ? 1 : 0,
            Choice = _cozyReplay ? _game.Data.Rain.Choice : null };
        _rainLastTick = _clock.Elapsed.TotalSeconds;
    }
    private void CancelRainSceneAnimation()
    {
        _rainPending = null; _rainActivity = null; _rainElapsed = 0; _rainResting = false;
        _rainReadPage = 0;
        _rainLetterDropAt = 0; _rainCarriedLetter.Visibility = Visibility.Collapsed;
        _rainDoorScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); _rainDoorScale.ScaleX = 1;
        _towelMove.BeginAnimation(TranslateTransform.XProperty, null); _towelMove.X = 0;
        _letterFold.BeginAnimation(ScaleTransform.ScaleXProperty, null); _letterFold.ScaleX = 1;
        _poseUntil = DateTime.MinValue;
        _rainTowel.Visibility = _rainLetter.Visibility = _rainLetterText.Visibility = _rainProgress.Visibility = Visibility.Collapsed;
    }
    private string RainSceneIntroduction => CozyRainStep switch {
        0 => "门外传来轻轻的叫声。它从鱼店回来了，还护着一张被雨打湿的纸条。",
        1 => $"接着陪它吧。毛巾擦过 {RainSceneData.Wipes}/3 次，纸条还等着你们一起读。",
        2 => "身上的雨水干了，纸条也读完了。今晚的这些小事，都可以记下来了。",
        _ => "今晚没有急着要做完的事。你在就好。"
    };
    private string RainSceneHint => _rainResting ? (_cozyLamp ? "灯光柔柔的，它在你身边睡着了。" : "灯关了，窗外的雨声陪它入睡。") :
        RainAnimating ? _rainPending == "company" ? "雨还在下，它慢慢把尾巴靠了过来。" : "动作放轻一点，它正在回应你。" :
        CozyRainStep == 0 ? (_cozyLamp ? "门外是熟悉的脚步声，打开门接它回来。" : "门外传来轻叫。先留一盏灯，再接它回家。") :
        CozyRainStep == 2 ? "毛巾收好了，纸条读完了，窗边也留下了你们的位置。" :
        CozyRainStep >= 3 ? (_cozyLamp ? "灯还亮着。擦擦毛、看看信，或者靠在一起歇一会儿。" : "屋里暗下来了。可以看雨、休息，也可以再点亮台灯。") :
        _rainActivity == RainChoice.Care ? RainSceneData.Wipes >= 3 ? "毛巾叠好了，身上的雨水也干了。接着看看纸条，或者陪它听听雨。" : $"它把下巴靠过来了。轻轻擦干耳朵、背毛和小爪子（{RainSceneData.Wipes}/3）。" :
        _rainActivity == RainChoice.Letter ? RainSceneData.LetterStage >= 2 ? "老板的约定读完了。可以翻回去再看看，或者陪它做别的事。" : "纸条的背面还有一句话。你们可以慢慢读，不急着收起来。" :
        $"先做的那件事，它会记得。擦干 {RainSceneData.Wipes}/3 · 读信 {RainSceneData.LetterStage}/2 · 陪伴 {(RainSceneData.SatTogether ? "已留下" : "还没坐下")}";

    private void AddRainSceneHotspots(Action<string, Rect, Action, bool> spot)
    {
        spot(_cozyLamp ? "关灯" : "开灯", new(794,132,77,110), ToggleCozyLamp, false);
        if (CozyRainStep == 0) {
            spot("开门接它回家", new(947,95,101,265), () => {
                if (!_cozyLamp) { SpeakBriefly("屋里有点暗，先帮我留一盏灯吧。 "); return; }
                BeginCozyAction("rainEnter", 720);
                _rainDoorScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.12, TimeSpan.FromMilliseconds(650)));
            }, false);
            return;
        }
        var free = CozyRainStep >= 3;
        void Choose(RainChoice choice)
        {
            if (_rainResting) { _rainResting = false; _poseUntil = DateTime.MinValue; }
            _rainActivity = null;
            BeginCozyAction("rain" + choice, choice == RainChoice.Company ? 150 : choice == RainChoice.Care ? 670 : 730);
        }
        if (CozyRainStep == 1 || free) {
            spot("拿起毛巾", new(875,205,65,45), () => Choose(RainChoice.Care), RainSceneData.Wipes >= 3);
            spot("一起看纸条", new(832,252,70,40), () => Choose(RainChoice.Letter), RainSceneData.LetterStage >= 2);
            spot("在窗边陪它", new(85,140,245,95), () => Choose(RainChoice.Company), RainSceneData.SatTogether);
        }
        if (_rainActivity == RainChoice.Care && (RainSceneData.Wipes < 3 || free))
            spot("轻轻擦一擦", new(Math.Clamp(_x + 20, 0, 900),285,155,140), () => StartRainObjectAnimation("wipe"), false);
        if (_rainActivity == RainChoice.Letter)
            spot(RainSceneData.LetterStage == 0 ? "展开纸条" : "翻看纸条", new(410,130,250,270), () => StartRainObjectAnimation("letter"), false);
        if (CozyRainStep == 2)
            spot("把这一晚记下来", new(832,235,100,90), () => {
                ShowCozyRainPage();
            }, false);
        if (free) spot(_rainResting ? "轻轻叫醒" : "陪它休息", new(500,285,180,110), () => {
            if (_rainResting) { _rainResting = false; _poseUntil = DateTime.MinValue; RefreshCozy(); SpeakBriefly("我醒着呢。再陪你一会儿。 "); }
            else BeginCozyAction("rainRest", 520);
        }, false);
    }
    private void CompleteRainApproach(string action)
    {
        if (action == "rainEnter") {
            _rainLetterDropAt = _clock.Elapsed.TotalSeconds + 0.8; _rainLetterDropX = _x + 70;
            AdvanceCozyRain(0, null);
            _rainDoorScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.12, 1, TimeSpan.FromMilliseconds(700)));
            return;
        }
        if (action == "rainRest") {
            _rainActivity = null; _rainResting = true; _pose = PetState.Sleeping; _poseUntil = DateTime.Now.AddHours(1);
            _sound?.Play(SoundCue.Purr); RefreshCozy(); SpeakBriefly("我在这儿睡一会儿。你不用急着走。 "); return;
        }
        _rainActivity = action switch { "rainCare" => RainChoice.Care, "rainLetter" => RainChoice.Letter, _ => RainChoice.Company };
        if (_rainActivity == RainChoice.Letter) _rainReadPage = RainSceneData.LetterStage;
        RefreshCozy();
        if (_rainActivity == RainChoice.Company) StartRainObjectAnimation("company");
        else SpeakBriefly(_rainActivity == RainChoice.Care ? "我不躲。你轻轻擦就好。" : "这张纸条，是老板托我带给你的。 ");
    }
    private void StartRainObjectAnimation(string action)
    {
        if (_cozyStory != 2 || _dialogue.IsOpen || _routine.Busy || RainAnimating) return;
        _rainPending = action; _rainElapsed = 0; _rainLastTick = _clock.Elapsed.TotalSeconds;
        if (action == "letter") _rainReadPage = RainSceneData.LetterStage < 2 ? RainSceneData.LetterStage + 1 : _rainReadPage == 1 ? 2 : 1;
        _poseUntil = DateTime.Now.AddSeconds(action == "company" ? 6 : 2);
        _pose = action == "company" ? PetState.Watching : PetState.Petted;
        RefreshCozy();
        if (action == "wipe") {
            _towelMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-14, 14, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) });
            _sound?.Play(SoundCue.Purr);
        } else if (action == "letter") {
            _letterFold.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.06, 1, TimeSpan.FromMilliseconds(1000)));
        } else SpeakBriefly("我想在这儿坐一小会儿。你也在，对吗？");
    }
    private void CompleteRainObjectAnimation()
    {
        var pending = _rainPending;
        _rainPending = null;
        if (pending == null || _cozyStory != 2 || !_sceneMode) return;
        var choice = pending == "wipe" ? RainChoice.Care : pending == "letter" ? RainChoice.Letter : RainChoice.Company;
        if (CozyRainStep == 1 && !(choice == RainChoice.Letter && RainSceneData.LetterStage >= 2)) {
            if (_cozyReplay) StoryGame.ApplyRainInteraction(_rainSceneLocal, choice);
            else {
                bool changed = false;
                if (!Act(() => changed = _game.RecordRainInteraction(choice))) { _rainReadPage = RainSceneData.LetterStage; RefreshCozy(); return; }
                if (!changed) { RefreshCozy(); SpeakBriefly("这件小事已经做过了。还可以陪我看看别处。 "); return; }
            }
        } else if (_cozyLiving) {
            if (choice == RainChoice.Care) _rainSceneLocal.Wipes = (_rainSceneLocal.Wipes + 1) % 4;
            else if (choice == RainChoice.Letter) _rainSceneLocal.LetterStage = _rainSceneLocal.LetterStage == 2 ? 1 : _rainSceneLocal.LetterStage + 1;
            else _rainSceneLocal.SatTogether = true;
        }
        RefreshCozy();
        var line = choice switch {
            RainChoice.Care => RainSceneData.Wipes switch { 1 => "耳朵尖不冷了。它放松下来，把头靠向毛巾。", 2 => "背上的水擦干了。它抖抖毛，又把小爪子递过来。", _ => "现在暖和了。谢谢你没有催我。" },
            RainChoice.Letter => RainSceneData.LetterStage == 1 ? "老板写着：雨大就别急着来，家里总有人等你。背面似乎还有字。" : "背面写着：周末带孩子来认认你家的门。原来，朋友也惦记着这里。",
            _ => "雨声慢慢变轻了。它把尾巴靠在你身边，这一次没有急着离开。"
        };
        if (CozyRainStep == 2) line += " 今晚的这些小事，都可以记下来了。";
        SpeakBriefly(line); _speechUntil = _clock.Elapsed.TotalSeconds + 7;
    }
    private void TickRainScene()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _rainLastTick, 0, 0.5); _rainLastTick = now;
        if (_cozyStory != 2 || !_sceneMode || _libraryOpen || !IsVisible || WindowState == WindowState.Minimized || !RainAnimating) return;
        _rainElapsed += dt;
        _rainProgress.Text = _rainPending == "company" ? $"一起听雨 · {Math.Min(5, (int)_rainElapsed)}/5" : _rainPending == "wipe" ? "轻轻擦干…" : "慢慢展开…";
        if (_rainElapsed >= (_rainPending == "company" ? 5 : 1.1)) CompleteRainObjectAnimation();
    }
    private void RefreshRainSceneVisuals()
    {
        var visible = _sceneMode && _cozyStory == 2;
        RainWeather.Visibility = RainDoorLayer.Visibility = RainPropLayer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        _rainDoor.Source = _rainDoors[_cozyLamp ? 1 : 0];
        _rainTowel.Visibility = _rainActivity == RainChoice.Care && (RainSceneData.Wipes < 3 || _rainPending == "wipe") ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(_rainTowel, _x + 70); Canvas.SetTop(_rainTowel, 315);
        _rainLetter.Visibility = _rainLetterText.Visibility = _rainActivity == RainChoice.Letter ? Visibility.Visible : Visibility.Collapsed;
        var page = _rainReadPage;
        _rainLetter.Source = _rainProps[page == 0 ? 1 : 3];
        _rainLetterText.Text = page == 0 ? "" : page == 1 ? "雨大就别急着来。\n家里总有人等你。" : "周末，带孩子来\n认认你家的门。\n\n—— 鱼店老板";
        _rainLetterText.Opacity = _rainPending == "letter" ? 0 : 1;
        Canvas.SetLeft(_rainLetter, 410); Canvas.SetTop(_rainLetter, 130);
        Canvas.SetLeft(_rainLetterText, 472); Canvas.SetTop(_rainLetterText, 202); _rainLetterText.Width = 136;
        _rainProgress.Visibility = RainAnimating ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(_rainProgress, Math.Clamp(_x, 80, 800)); Canvas.SetTop(_rainProgress, 438);
    }
    private void RenderRainScene(double now)
    {
        var visible = _sceneMode && _cozyStory == 2;
        RainWeather.Visibility = RainDoorLayer.Visibility = RainPropLayer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PetActor.Opacity = visible && CozyRainStep == 0 && _cozyAction != "rainEnter" ? 0 : 1;
        if (!visible) return;
        var carrying = _cozyAction == "rainEnter";
        var dropping = now < _rainLetterDropAt;
        _rainCarriedLetter.Visibility = carrying || dropping ? Visibility.Visible : Visibility.Collapsed;
        var t = dropping ? Math.Clamp(1 - (_rainLetterDropAt - now) / 0.8, 0, 1) : 0;
        t = t * t * (3 - 2 * t);
        Canvas.SetLeft(_rainCarriedLetter, carrying ? _x + 22 : _rainLetterDropX + (838 - _rainLetterDropX) * t);
        Canvas.SetTop(_rainCarriedLetter, carrying ? 355 : 325 - 93 * t);
        for (var i = 0; i < _sceneDrops.Count; i++) _sceneDrops[i].Y = (now * (75 + i % 4 * 9) + i * 31) % 260 - 25;
    }
}
