using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private BitmapImage? _visitorsScene;
    private int _selectedSticker = -1;
    private string _visitObservation = "";
    private bool ShowingGuests => !_fish && !_game.IsAway && _game.VisitActive && GameTabs.SelectedIndex == 7 && _game.Data.Visit.Step is 1 or 3;
    private void Stories_Click(object sender, RoutedEventArgs e) => GameTabs.SelectedIndex = 0;
    private void RefreshStoryHub()
    {
        StoryHub.Children.Clear();
        void Entry(string title, string state, int tab)
        {
            var button = new Button { Content = $"{title} · {state}" };
            button.Click += (_, _) => { if (tab is 5 or 6) { StartCozy(tab == 5 ? 1 : 2); return; } GameTabs.SelectedIndex = tab; Refresh(); };
            StoryHub.Children.Add(button);
        }
        var v = _game.Data.Visit;
        var shop = _game.Data.Shop;
        Entry(StoryGame.ShopTitle, shop.Step == 4 ? "已完成" : shop.Started ? shop.Paused ? "可以继续" : "正在发生" : "可以开始", 8);
        Entry(StoryGame.VisitTitle, v.Step == 4 ? "已完成" : v.Started ? v.Paused ? "可以继续" : "正在发生" : "可以开始", 7);
        Entry("老板没来开门的那天", _game.Data.FollowUp.Step == 3 ? "已完成" : _game.Data.FollowUp.Started ? "可以继续" : _game.CanStartFollowUp ? "可以开始" : "尚未开启", 3);
        Entry(StoryGame.BellMemoryTitle, _game.Data.BellSearch.Completed ? "已完成" : _game.BellUnfinished ? "可以继续" : _game.CanStartBell ? "可以开始" : "尚未开启", 5);
        Entry(StoryGame.RainTitle, _game.RainCompleted ? "已完成" : _game.Data.Rain.Started ? "可以继续" : _game.CanStartRain ? "可以开始" : "尚未开启", 6);
    }
    private void VisitPause_Click(object sender, RoutedEventArgs e)
    {
        if (_game.VisitActive) {
            if (!Act(_game.PauseVisit)) return;
            _routine.Stop(); _routine.Completed.Clear(); _visitObservation = "";
            Bubble.Text = "画本先留在这里。忙完了，我们再接着画。";
        } else if (!_routine.Busy && _routine.Completed.Count == 0) {
            if (!Act(_game.ResumeVisit)) return;
            ShowHome();
        }
        Refresh();
    }
    private void RefreshVisit()
    {
        var v = _game.Data.Visit;
        var active = _game.VisitActive && !_game.IsAway && !_game.BellActive;
        VisitHeading.Text = v.Step == 4 ? "朋友来做客 · 留在家里的地图" : new[] { "一 · 准备一个下午", "二 · 朋友到门口了", "三 · 小强带路", "四 · 一起画小窝地图" }[Math.Clamp(v.Step, 0, 3)];
        VisitBody.Text = Named(!v.Started ? _game.VisitIntroduction : v.Paused && v.Step < 4 ? "朋友把画本留在桌上。已经准备的东西和画好的部分都还在，等你有空再继续。" : v.Step switch {
            0 => _game.VisitIntroduction + "\n老板说不用忙。你还是想准备两件小事。",
            1 => "门口传来轻轻的敲门声。老板把带来的水果放下，孩子站在门边，等小强先看看她。" + (v.BellSlot >= 0 ? $"她先注意到{new[] { "窗边", "展示台", "窝边" }[v.BellSlot]}的铃铛：这个声音真好听。" : ""),
            2 => _visitObservation.Length > 0 ? _visitObservation : _game.VisitGreeting + "\n孩子翻开画本：带我看看你的家吧。",
            3 => "孩子把窗光、纸箱和星星画成三枚贴纸：每一张地图，都可以有自己的走法。小强坐在旁边，等你选好它们的位置。",
            _ => _game.Data.Memories.FirstOrDefault(m => m.Gift == StoryGame.VisitGiftName)?.Text ?? _game.VisitEnding
        });
        VisitPause.Visibility = _game.VisitUnfinished ? Visibility.Visible : Visibility.Collapsed;
        VisitPause.Content = _game.VisitActive ? "先忙别的" : "继续做客";
        VisitPause.IsEnabled = !_game.IsAway && !_game.BellActive && (_game.VisitActive || !_routine.Busy && _routine.Completed.Count == 0);
        VisitActions.Children.Clear(); MapActions.Children.Clear();
        void Add(string label, Action action, bool enabled = true)
        {
            var button = new Button { Content = label, IsEnabled = enabled };
            button.Click += (_, _) => action(); VisitActions.Children.Add(button);
        }
        if (!v.Started) Add("准备迎接朋友", () => {
            if (!Act(_game.StartVisit) || !_game.VisitActive) return;
            _routine.Stop(); _pendingCare = null; _rainReplayStep = _replayIndex = -1; _returnHomeAt = 0;
            ShowHome(); Refresh();
        }, _game.CanStartVisit);
        else if (active && v.Step == 0) {
            foreach (var prep in Enum.GetValues<VisitPrep>()) {
                var toggle = new CheckBox { Content = StoryGame.PrepNames[(int)prep], IsChecked = v.Preparations.Contains(prep), Margin = new Thickness(0, 8, 20, 8), IsEnabled = v.Preparations.Contains(prep) || v.Preparations.Count < 2 };
                toggle.Click += (_, _) => Act(() => _game.TogglePreparation(prep)); VisitActions.Children.Add(toggle);
            }
            Add("请朋友进来", () => {
                bool changed = false; if (!Act(() => changed = _game.InviteGuests()) || !changed) return;
                _routine.Stop(); _target = 250; RefreshVisit();
            }, v.Preparations.Count == 2);
        } else if (active && v.Step == 1) {
            foreach (var welcome in Enum.GetValues<VisitWelcome>()) Add(welcome == VisitWelcome.Together ? "陪它一起迎接" : "让它慢慢适应", () => {
                if (!Act(() => _game.WelcomeGuests(welcome))) return;
                _visitObservation = ""; RefreshVisit();
            });
        } else if (active && v.Step == 2) {
            for (var i = 0; i < 3; i++) {
                var location = i;
                Add($"{StoryGame.TourNames[i]} · {(v.Observed[i] ? "看过了" : "去看看")}", () => TourVisit(location), !_routine.Busy && _routine.Completed.Count == 0);
            }
            Add("一起画地图", () => { if (Act(() => _game.BeginVisitMap())) RefreshVisit(); }, v.Observed.All(x => x) && !_routine.Busy);
        }
        MapPalette.Children.Clear();
        var mapVisible = v.Step >= 3;
        MapView.Visibility = mapVisible ? Visibility.Visible : Visibility.Collapsed;
        if (active && v.Step == 3) {
            for (var i = 0; i < 3; i++) {
                var sticker = i;
                var button = new ToggleButton { Content = TourSticker(i, 42), Width = 62, Height = 54, Margin = new Thickness(0, 0, 12, 0), IsChecked = _selectedSticker == i, ToolTip = StoryGame.TourNames[i] };
                System.Windows.Automation.AutomationProperties.SetName(button, "贴纸：" + StoryGame.TourNames[i]);
                Point start = default;
                button.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(button);
                button.Click += (_, _) => { _selectedSticker = sticker; RefreshVisit(); };
                button.MouseMove += (_, e) => {
                    var p = e.GetPosition(button);
                    if (e.LeftButton == MouseButtonState.Pressed && (Math.Abs(p.X - start.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(p.Y - start.Y) > SystemParameters.MinimumVerticalDragDistance)) {
                        _selectedSticker = sticker;
                        DragDrop.DoDragDrop(button, new DataObject("XiaoQiang.VisitSticker", sticker), DragDropEffects.Copy);
                    }
                };
                MapPalette.Children.Add(button);
            }
            var finish = new Button { Content = "把地图留在家里", IsEnabled = _game.CanFinishVisit };
            finish.Click += (_, _) => { if (Act(() => _game.FinishVisit(DateTimeOffset.UtcNow))) { Bubble.Text = "下次来，就沿着这张地图找我。"; Refresh(); } };
            MapActions.Children.Add(finish);
        }
        if (mapVisible) DrawVisitMap(VisitMap, active && v.Step == 3);
        UpdateVisitStatus();
        if (!_fish) {
            _visitorsScene ??= LoadVisitArt();
            SceneImage.Source = ShowingGuests ? _visitorsScene : _homeScene;
            HomeObjects.Visibility = BoxFront.Visibility = BoxSpot.Visibility = ShowingGuests ? Visibility.Collapsed : Visibility.Visible;
            PropsLayer.Visibility = ClueLayer.Visibility = ShowingGuests ? Visibility.Collapsed : Visibility.Visible;
            HomeTitle.Text = ShowingGuests ? "朋友来做客 · 一个共同的下午" : $"{_profile.Name}的小窝";
        }
    }
    private static BitmapImage LoadVisitArt()
    {
        var bitmap = new BitmapImage(new Uri("pack://application:,,,/XiaoQiangPet;component/Assets/Story/visitors-v06.png")); bitmap.Freeze(); return bitmap;
    }
    private void TourVisit(int location)
    {
        if (!_game.VisitActive || _game.Data.Visit.Step != 2 || _routine.Busy || _routine.Completed.Count > 0) return;
        RequestHome((HomeActivity)((int)HomeActivity.TourWindow + location), true, new double[] {75, 535, 875}[location]);
        Bubble.Text = $"带朋友到{StoryGame.TourNames[location]}看看。"; RefreshVisit();
    }
    private void CompleteVisitTour(HomeVisit visit)
    {
        if (visit.Activity < HomeActivity.TourWindow || visit.Activity > HomeActivity.TourBed || visit.AttendedSeconds < 2.4) return;
        try {
            var line = _game.ObserveVisit((int)visit.Activity - (int)HomeActivity.TourWindow);
            if (line.Length > 0) { _visitObservation = line; Bubble.Text = Named(line); RefreshVisit(); }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StatusText.Text = "这次发现未能保存，请稍后再看一次。"; }
    }
    private void UpdateVisitStatus()
    {
        var v = _game.Data.Visit;
        VisitStatus.Text = _game.VisitActive && v.Step == 2 ? _routine.Busy ? "小强正在带路，稍等它停下来。" : $"画本里的角落：{v.Observed.Count(x => x)}/3"
            : v.Started && v.Step == 0 ? $"准备事项：{v.Preparations.Count}/2" : v.Step == 3 ? $"贴纸：{v.Stickers.Count(i => i >= 0)}/3" : "";
        if (_game.VisitActive && v.Step == 2) foreach (var button in VisitActions.Children.OfType<Button>())
            button.IsEnabled = !_routine.Busy && _routine.Completed.Count == 0 && (button.Content.ToString() != "一起画地图" || v.Observed.All(x => x));
    }
    private void DrawVisitMap(Canvas map, bool editable)
    {
        map.Children.Clear();
        var path = new Polyline { Points = new PointCollection {new(130,115),new(410,140),new(690,105)}, Stroke = Brushes.CadetBlue, StrokeThickness = 4, StrokeDashArray = new DoubleCollection {2,2} };
        map.Children.Add(path);
        for (var i = 0; i < 3; i++) {
            var slot = i; var sticker = _game.Data.Visit.Stickers[i];
            var button = new Button { Width = 180, Height = 128, Padding = new Thickness(8), Content = sticker < 0 ? new TextBlock { Text = "+", FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center } : TourSticker(sticker, 90), AllowDrop = editable, ToolTip = $"地图位置 {i + 1}", IsEnabled = editable };
            System.Windows.Automation.AutomationProperties.SetName(button, $"地图位置 {i+1}：{(sticker < 0 ? "空着" : StoryGame.TourNames[sticker])}");
            button.Click += (_, _) => { if (_selectedSticker >= 0) Act(() => _game.PlaceVisitSticker(_selectedSticker, slot)); };
            button.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent("XiaoQiang.VisitSticker") ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            button.Drop += (_, e) => { if (e.Data.GetData("XiaoQiang.VisitSticker") is int value) Act(() => _game.PlaceVisitSticker(value, slot)); e.Handled = true; };
            Canvas.SetLeft(button, 45 + i * 280); Canvas.SetTop(button, 35); map.Children.Add(button);
            if (editable && sticker >= 0) {
                var clear = new Button { Content = "×", Width = 30, Height = 30, Padding = new Thickness(0), ToolTip = "取下这枚贴纸" };
                clear.Click += (_, _) => Act(() => _game.ClearVisitSticker(slot)); Canvas.SetLeft(clear, 205+i*280); Canvas.SetTop(clear, 22); map.Children.Add(clear);
            }
        }
        var history = _game.Data.Visit;
        var details = history.BellSlot >= 0 ? $"  ·  铃铛在{new[]{"窗边","展示台","窝边"}[history.BellSlot]}" : "";
        if (history.RainChoice is { } rain) details += "  ·  " + StoryGame.RainGifts[(int)rain];
        var signature = new TextBlock { Text = "我们的家" + details, FontSize = 15, Foreground = Brushes.DarkSlateGray };
        Canvas.SetLeft(signature, 35); Canvas.SetTop(signature, 180); map.Children.Add(signature);
        if (history.Preparations.Contains(VisitPrep.Keepsake)) for (var i = 0; i < 2; i++) {
            var heart = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 12,22 C -12,6 4,-8 12,3 C 20,-8 36,6 12,22"), Fill = Brushes.IndianRed };
            Canvas.SetLeft(heart, 750 + i*32); Canvas.SetTop(heart, 177); map.Children.Add(heart);
        } else {
            var palm = new Ellipse { Width=19, Height=14, Fill=Brushes.CadetBlue };
            Canvas.SetLeft(palm,774); Canvas.SetTop(palm,185); map.Children.Add(palm);
            for(var i=0;i<3;i++) { var toe=new Ellipse {Width=7,Height=8,Fill=Brushes.CadetBlue}; Canvas.SetLeft(toe,771+i*9); Canvas.SetTop(toe,176); map.Children.Add(toe); }
        }
    }
    private static FrameworkElement TourSticker(int type, double size)
    {
        var canvas = new Canvas { Width = 100, Height = 100 };
        if (type == 0) {
            canvas.Children.Add(new Rectangle { Width = 70, Height = 76, Margin = new Thickness(15,12,0,0), Fill = Brushes.LightCyan, Stroke = Brushes.Teal, StrokeThickness = 4 });
            canvas.Children.Add(new Line { X1=50,Y1=12,X2=50,Y2=88,Stroke=Brushes.Teal,StrokeThickness=4 });
            canvas.Children.Add(new Line { X1=15,Y1=50,X2=85,Y2=50,Stroke=Brushes.Teal,StrokeThickness=4 });
        } else if (type == 1) {
            canvas.Children.Add(new Polygon { Points = new PointCollection {new(12,35),new(50,17),new(88,35),new(88,75),new(50,93),new(12,75)}, Fill = Brushes.LightSalmon, Stroke=Brushes.IndianRed,StrokeThickness=3 });
            canvas.Children.Add(new Polyline { Points = new PointCollection {new(12,35),new(50,55),new(88,35),new(50,55),new(50,93)}, Stroke=Brushes.IndianRed,StrokeThickness=3 });
        } else canvas.Children.Add(new Polygon { Points=new PointCollection {new(50,8),new(62,35),new(92,39),new(70,60),new(76,90),new(50,75),new(24,90),new(30,60),new(8,39),new(38,35)},Fill=Brushes.Gold,Stroke=Brushes.DarkGoldenrod,StrokeThickness=3 });
        return new Viewbox { Width=size, Height=size, Child=canvas };
    }
}
