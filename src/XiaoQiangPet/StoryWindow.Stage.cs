using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private static readonly string[] SlotNames = ["窗边", "展示台", "窝边"];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TranslateTransform _motion = new();
    private readonly ScaleTransform _facing = new(1, 1);
    private BitmapSource? _homeScene, _fishScene;
    private SoundService? _sound;
    private bool _fish, _syncAudio;
    private double _x = 390, _target = 390, _speed, _distance, _lastRender, _nextWander = 4, _returnHomeAt;
    private double _poseStarted, _nextBlink = 5, _blinkUntil;
    private PetState _lastPose = PetState.Idle;
    private string? _lastFrame;
    private double _audioDue;
    private int _replayIndex = -1, _nextReplay;
    private double _turnHold;
    private double _bodyBob;
    private int _direction = -1;

    private string Named(string text) => text.Replace("小强", _profile.Name);

    private void InitializeStage()
    {
        var atlas = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/scenes-v02.png"));
        atlas.Freeze();
        // The generated atlas has a thin separator; exclude it from both views.
        _homeScene = new CroppedBitmap(atlas, new Int32Rect(0, 0, atlas.PixelWidth, atlas.PixelHeight / 2 - 5));
        _fishScene = new CroppedBitmap(atlas, new Int32Rect(0, atlas.PixelHeight / 2 + 5, atlas.PixelWidth, atlas.PixelHeight / 2 - 5));
        _homeScene.Freeze(); _fishScene.Freeze();
        _closedScene = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/closed-shop-v03.png"));
        _closedScene.Freeze();
        PetActor.RenderTransform = _motion;
        var petTransforms = new TransformGroup(); petTransforms.Children.Add(_facing); petTransforms.Children.Add(_inspectLean);
        PetImage.RenderTransform = petTransforms;
        _sound = new SoundService(() => !_game.Data.Muted, () => _game.Data.Volume);
        _syncAudio = true;
        MuteToggle.IsChecked = _game.Data.Muted; VolumeSlider.Value = _game.Data.Volume;
        _syncAudio = false;
        _v04UiSync = true; LightPicker.SelectedIndex = (int)_game.Data.Room.Light; _v04UiSync = false;
        if (_game.Data.Destination == 0 || _game.Data.FollowUp.Started && _game.Data.FollowUp.Step < 3) ShowFish(); else ShowHome();
        if (!_game.IsAway && !_game.BellActive && _game.Data.Habits.Counts[0] >= 3) RequestHome(HomeActivity.Window, false);
        CompositionTarget.Rendering += RenderStage;
        Closed += (_, _) => { CompositionTarget.Rendering -= RenderStage; if (_audioDue > 0) SaveAudio(); _sound.Dispose(); };
    }

    private void ShowHome()
    {
        if (_fish) { _routine.Clear(); _motion.Y = 0; }
        _fish = false; SceneImage.Source = _homeScene;
        HomeObjects.Visibility = BoxFront.Visibility = BoxSpot.Visibility = Visibility.Visible;
        HomeTitle.Text = $"{_profile.Name}的小窝";
        _target = 390; _nextWander = _clock.Elapsed.TotalSeconds + 6;
        RenderProps();
        RenderClues(); RenderLight(); RefreshBell();
    }
    private void ShowFish()
    {
        _routine.Clear(); _pendingCare = null; _motion.Y = 0;
        _fish = true; SceneImage.Source = _fishScene; HomeTitle.Text = "巷口鱼店 · 老朋友的午后";
        if (_game.Data.FollowUp.Started && _game.Data.FollowUp.Step < 2) { SceneImage.Source = _closedScene; HomeTitle.Text = "巷口鱼店 · 今天的门没有开"; }
        HomeObjects.Visibility = BoxFront.Visibility = BoxSpot.Visibility = Visibility.Collapsed;
        _target = _profile.Curiosity < 35 ? 180 : 510;
        _nextWander = _clock.Elapsed.TotalSeconds + 8;
        RenderProps();
        RenderClues(); RenderLight(); RefreshBell();
    }
    private void Home_Click(object sender, RoutedEventArgs e) { if (_game.ShopActive) { GameTabs.SelectedIndex = 8; Bubble.Text = "可以在串门故事里先回家，下次继续。"; return; } _replayIndex = -1; _returnHomeAt = 0; ShowHome(); Refresh(); }
    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        if (_game.IsAway || _game.BellActive || _game.VisitActive || _game.Data.Chapters[0] == 0) { Bubble.Text = "先完成这次探索，再回来重温吧。"; return; }
        ReplayClassic(_nextReplay++ % _game.Data.Chapters[0]);
    }
    private void Watch_Click(object sender, RoutedEventArgs e)
    {
        if (_game.ShopActive) { GameTabs.SelectedIndex = 8; return; }
        if (_game.VisitActive) { Bubble.Text = "先陪陪家里的朋友，或者暂时搁下这次做客。"; return; }
        if (_game.BellActive) { Bubble.Text = "先找回铃铛，再出门吧。"; return; }
        if (_game.Data.Destination is > 0) { Bubble.Text = "它还在另一条路上散步，等回来再去鱼店吧。"; return; }
        _returnHomeAt = 0;
        ShowFish();
        Bubble.Text = _game.Data.FollowUp.Started && _game.Data.FollowUp.Step < 2 ? "门边的纸条，原来留着今天的消息。" : _game.Recollection.Length > 0 ? Named(_game.Recollection) : "老板把门留着。今天没什么事，也可以来坐坐。";
    }
    private void Depart(int place)
    {
        StartClassic(place);
    }
    private void RenderStage(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastRender, 0, 0.05); _lastRender = now;
        if (WindowState == WindowState.Minimized || _libraryOpen) return;
        RenderV04(now, dt);
        RenderRain(now);
        RenderRainScene(now);
        var away = _game.IsAway && !_fish;
        PetActor.Visibility = away ? Visibility.Hidden : Visibility.Visible;
        if (away) return;
        _routine.Update(dt, _x, _speed);
        if (_routine.Busy) _target = _routine.Phase == HomePhase.Approaching ? _routine.Target : _x;
        if (ShowingGuests) _target = Math.Min(_target, 300);
        var interacting = DateTime.Now <= _poseUntil || _routine.Phase is HomePhase.Entering or HomePhase.Staying or HomePhase.Leaving;
        var delta = _target - _x;
        var maximum = _cozyStory != 0 && _routine.Phase == HomePhase.Approaching ? 135 : 42 + _profile.Activity * 0.35;
        var wanted = interacting || Math.Abs(delta) < 0.8 ? 0 : Math.Sign(delta) * Math.Min(maximum, Math.Sqrt(2 * 130 * Math.Abs(delta)));
        if (wanted != 0 && Math.Sign(wanted) != _direction) {
            wanted = 0;
            if (Math.Abs(_speed) < 3) {
                _turnHold += dt;
                if (_turnHold >= 0.18) { _direction = Math.Sign(delta); _turnHold = 0; }
            } else _turnHold = 0;
        } else _turnHold = 0;
        _speed += Math.Clamp(wanted - _speed, -150 * dt, 150 * dt);
        var step = _speed * dt;
        if (Math.Sign(step) == Math.Sign(delta) && Math.Abs(step) > Math.Abs(delta)) { step = delta; _speed = 0; }
        _x = Math.Clamp(_x + step, 10, 875); _distance += Math.Abs(step);
        _motion.X = _x - 390;
        var walking = Math.Abs(_speed) > 3 && !interacting;
        var pose = walking ? PetState.Walking : DateTime.Now <= _poseUntil ? _pose : PetState.Idle;
        if (_routine.Phase == HomePhase.Staying) pose = _routine.Activity switch {
            HomeActivity.Bed => PetState.Sleeping,
            HomeActivity.Cuddle => PetState.Petted,
            HomeActivity.Box => PetState.Watching,
            HomeActivity.Window => PetState.Watching,
            >= HomeActivity.InspectWindow => PetState.Watching,
            _ => PetState.Idle
        };
        if (_routine.Phase == HomePhase.Entering && _routine.Activity == HomeActivity.Bed) pose = PetState.Grooming;
        if (_routine.Phase is HomePhase.Entering or HomePhase.Leaving && _routine.Activity is HomeActivity.Window or HomeActivity.InspectWindow or HomeActivity.InspectBox or HomeActivity.InspectSofa or HomeActivity.Sniff or HomeActivity.PickBell or HomeActivity.TourWindow or HomeActivity.TourBox or HomeActivity.TourBed)
            pose = PetState.Watching;
        if (_routine.Phase == HomePhase.Leaving && _routine.Activity == HomeActivity.Bed) pose = PetState.Stretching;
        if (pose != _lastPose) { _poseStarted = now; _lastPose = pose; }
        // Advance footfalls by actual distance; slow frames as the pet comes to rest.
        var frames = _skin.Animations[pose];
        var rate = Math.Max(1, _skin.GetFrameRate(pose));
        var index = walking ? (int)(_distance / 7.5) % frames.Length : pose == PetState.Idle ? 0 : (int)((now - _poseStarted) * rate) % frames.Length;
        var frame = frames[index];
        if (pose == PetState.Idle && now >= _nextBlink) { _blinkUntil = now + 0.22; _nextBlink = now + 5 + Random.Shared.NextDouble() * 4; }
        if (pose == PetState.Idle && now < _blinkUntil && _skin.BlinkFrames.Length > 0)
            frame = _skin.BlinkFrames[Math.Min(_skin.BlinkFrames.Length - 1, (int)((0.22 - (_blinkUntil - now)) / 0.22 * _skin.BlinkFrames.Length))];
        if (frame != _lastFrame) { PetImage.Source = _images[frame]; _lastFrame = frame; }
        // Turn through a brief front-facing pause, never compress the cat through zero width.
        var sizeScale = _frameScales.GetValueOrDefault(frame, 1.0);
        _facing.ScaleX = (walking ? (_direction > 0 ? -1 : 1) : 1) * sizeScale;
        _facing.ScaleY = sizeScale;
        var bobTarget = walking ? -Math.Abs(Math.Sin(_distance / 7.5 * Math.PI / 4)) * 1.2 : Math.Sin(now * 1.7) * 0.65;
        _bodyBob += (bobTarget - _bodyBob) * (1 - Math.Exp(-12 * dt));
        _motion.Y = _routine.Elevation + _bodyBob;
        PetShadow.Opacity = _routine.Elevation < -5 ? 0 : 1;
    }

    private void Audio_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncAudio) return;
        if (MuteToggle.IsChecked == true) { _sound?.Stop(); _ambientPurr = false; }
        _audioDue = _clock.Elapsed.TotalSeconds + 0.1;
    }
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready && !_syncAudio) _audioDue = _clock.Elapsed.TotalSeconds + 0.3;
    }
    private void ClearSlot_Click(object sender, RoutedEventArgs e) => Act(() => _game.Place("", SlotPicker.SelectedIndex));
    private void RememberGift(string gift)
    {
        var memory = _game.Data.Memories.FirstOrDefault(m => m.Gift == gift);
        if (memory == null) return;
        Bubble.Text = gift switch {
            StoryGame.ShopGift => "这是我们一起出门的那一天。下次，我还想和你一起去。",
            "鱼店小票" => "这不是废纸，是我第一天帮忙的证明。",
            "蓝色纽扣" => "这颗纽扣，装着老板讲过的早晨。",
            "掌印围裙" => "不用每天去。有空，就有人等我。",
            _ => $"看到{gift}，就想起那天的事。"
        };
        if (!_showingEvent && _replayIndex < 0) { StoryTitle.Text = memory.Title; StoryBody.Text = Named(memory.Text); }
        if (gift == StoryGame.Gifts[9]) SaySharedMemory(MemoryContext.Bell);
    }
    private void RenderProps()
    {
        PropsLayer.Children.Clear();
        _bellRotation = null;
        if (_fish) return;
        for (var slot = 0; slot < 3; slot++) {
            var gift = _game.Data.Placements[slot];
            if (string.IsNullOrEmpty(gift)) continue;
            if (gift == StoryGame.Gifts[9] && _game.BellUnfinished) continue;
            var art = CreateGift(gift, 62);
            art.ToolTip = gift; art.Cursor = System.Windows.Input.Cursors.Hand;
            art.MouseLeftButtonDown += (_, _) => { if (gift == StoryGame.VisitGiftName) { GameTabs.SelectedIndex = 7; SaySharedMemory(MemoryContext.Visit); return; } if (gift == StoryGame.Gifts[9]) _bellSwingStart = _clock.Elapsed.TotalSeconds; VisitGift(gift, true); };
            if (gift == StoryGame.Gifts[9]) { _bellRotation = new RotateTransform(); art.RenderTransformOrigin = new Point(0.5, 0.1); art.RenderTransform = _bellRotation; }
            Canvas.SetLeft(art, new double[] { 210, 475, 935 }[slot]);
            Canvas.SetTop(art, new double[] { 207, 255, 263 }[slot]);
            PropsLayer.Children.Add(art);
        }
    }

    private FrameworkElement CreateGift(string gift, double size)
    {
        if (gift == StoryGame.VisitGiftName) {
            var map = new Canvas { Width = 840, Height = 210, Background = Brushes.Honeydew };
            DrawVisitMap(map, false); return new Viewbox { Width = size, Height = size, Child = map };
        }
        var canvas = new Canvas { Width = 80, Height = 80 };
        void Shape(Shape shape, double x, double y) { Canvas.SetLeft(shape, x); Canvas.SetTop(shape, y); canvas.Children.Add(shape); }
        var ink = new SolidColorBrush(Color.FromRgb(57, 85, 86));
        if (gift == StoryGame.ShopGift) {
            Shape(new Rectangle { Width = 70, Height = 58, Fill = Brushes.LightCoral, Stroke = ink, StrokeThickness = 3, RadiusX = 3, RadiusY = 3 }, 5, 12);
            Shape(new Rectangle { Width = 54, Height = 42, Fill = Brushes.Azure }, 13, 20);
            Shape(new Ellipse { Width = 23, Height = 18, Fill = Brushes.CadetBlue }, 28, 39);
            foreach (var x in new[] { 24, 36, 48 }) Shape(new Ellipse { Width = 9, Height = 11, Fill = Brushes.CadetBlue }, x, 26);
        } else if (gift == "叠好的小毛巾") {
            Shape(new Rectangle { Width = 65, Height = 24, RadiusX = 5, RadiusY = 5, Fill = Brushes.CadetBlue, Stroke = ink, StrokeThickness = 2 }, 7, 40);
            Shape(new Rectangle { Width = 61, Height = 24, RadiusX = 5, RadiusY = 5, Fill = Brushes.PaleTurquoise, Stroke = ink, StrokeThickness = 2 }, 9, 24);
            Shape(new Line { X1 = 0, X2 = 48, Y1 = 0, Y2 = 0, Stroke = Brushes.Teal, StrokeThickness = 2 }, 15, 40);
        } else if (gift == "雨夜书签") {
            Shape(new Polygon { Points = new PointCollection { new(22,10), new(57,10), new(57,70), new(39,59), new(22,70) }, Fill = Brushes.MistyRose, Stroke = ink, StrokeThickness = 2 }, 0, 0);
            Shape(new Ellipse { Width = 5, Height = 5, Fill = ink }, 37, 17);
            Shape(new Line { X1 = 0, X2 = 5, Y1 = 0, Y2 = -14, Stroke = Brushes.Teal, StrokeThickness = 2 }, 39, 17);
            Shape(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 39,29 Q 21,47 39,48 Q 57,47 39,29 Z"), Fill = Brushes.CadetBlue }, 0, 0);
        } else if (gift == "归家铃铛") {
            Shape(new Ellipse { Width = 20, Height = 16, Stroke = ink, StrokeThickness = 3 }, 30, 6);
            Shape(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 20,55 L 25,31 Q 40,12 55,31 L 60,55 Z"), Fill = Brushes.Goldenrod, Stroke = ink, StrokeThickness = 2 }, 0, 0);
            Shape(new Ellipse { Width = 45, Height = 10, Fill = Brushes.DarkGoldenrod, Stroke = ink, StrokeThickness = 2 }, 18, 52);
            Shape(new Ellipse { Width = 10, Height = 10, Fill = ink }, 35, 59);
        } else if (gift == "蓝色纽扣") {
            Shape(new Ellipse { Width = 60, Height = 60, Fill = new SolidColorBrush(Color.FromRgb(104, 166, 184)), Stroke = ink, StrokeThickness = 3 }, 10, 10);
            foreach (var x in new[] { 27, 46 }) foreach (var y in new[] { 27, 46 }) Shape(new Ellipse { Width = 7, Height = 7, Fill = ink }, x, y);
        } else if (gift == "掌印围裙") {
            Shape(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 25,12 C 25,-2 55,-2 55,12 L 55,26 68,66 Q 40,77 12,66 L 25,26 Z"), Fill = new SolidColorBrush(Color.FromRgb(231, 155, 142)), Stroke = ink, StrokeThickness = 2 }, 0, 6);
            Shape(new Ellipse { Width = 20, Height = 16, Fill = ink }, 30, 43);
            foreach (var x in new[] { 26, 36, 46 }) Shape(new Ellipse { Width = 8, Height = 10, Fill = ink }, x, 32);
        } else {
            Shape(new Rectangle { Width = 55, Height = 66, Fill = Brushes.FloralWhite, Stroke = ink, StrokeThickness = 2, RadiusX = 2, RadiusY = 2 }, 12, 7);
            if (gift == "鱼店小票") {
                Shape(new Ellipse { Width = 25, Height = 10, Fill = new SolidColorBrush(Color.FromRgb(105, 166, 164)) }, 25, 20);
                Shape(new Polygon { Points = new PointCollection { new(49, 25), new(58, 18), new(58, 32) }, Fill = ink }, 0, 0);
                foreach (var y in new[] { 40, 48, 56 }) Shape(new Rectangle { Width = 33, Height = 2, Fill = ink }, 23, y);
            } else {
                var label = new TextBlock { Text = gift, Width = 44, FontSize = 12, TextAlignment = TextAlignment.Center, Foreground = ink };
                Canvas.SetLeft(label, 18); Canvas.SetTop(label, 25); canvas.Children.Add(label);
            }
        }
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }
}
