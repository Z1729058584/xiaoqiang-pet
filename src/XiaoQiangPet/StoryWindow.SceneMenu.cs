using System.Windows;
using System.Windows.Controls;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private void SceneStories_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        void Item(string label, Action run, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => run(); menu.Items.Add(item);
        }
        var available = !_routine.Busy && !_dialogue.IsOpen && !RainAnimating;
        Item("收藏与布置", () => OpenLibrary(1), available);
        Item("回忆册", () => OpenLibrary(2), available);
        Item("我们的习惯", () => OpenLibrary(4), available);
        menu.Items.Add(new Separator());
        Item("小巷地图", OpenWorldMap, available && _cozyStory == 0);
        Item(_game.Data.BellSearch.Completed ? "铃铛小窝 · 自由互动" : "铃铛去哪了 · 继续故事", () => StartCozy(1), available);
        Item(_game.RainCompleted ? "雨夜小窝 · 自由互动" : "你给我留的灯 · 继续故事", () => StartCozy(2), available);
        if (_game.Data.BellSearch.Completed)
            Item("重温找铃铛", () => ReplayCozy(1), available);
        if (_game.RainCompleted)
            Item("重温雨夜", () => ReplayCozy(2), available);
        menu.Items.Add(new Separator());
        Item("全部故事", () => LeaveScenes_Click(sender, e), available);
        menu.PlacementTarget = (Button)sender;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.MinWidth = 230; menu.HorizontalOffset = Math.Min(0, ((Button)sender).ActualWidth - 230);
        menu.IsOpen = true;
    }
    private void ReplayCozy(int story)
    {
        _cozyReplayRequested = true;
        try { StartCozy(story); }
        finally { _cozyReplayRequested = false; }
    }
}
