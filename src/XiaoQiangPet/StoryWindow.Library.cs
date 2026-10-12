using System.Windows;
using System.Windows.Controls;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private bool _libraryOpen, _changingPage;
    private int _returnTab, _memoryPage;
    private string? _previewGift;

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        var page = int.Parse((string)((RadioButton)sender).Tag);
        if (page == 0) {
            CloseLibrary();
            if (_routine.Busy || _dialogue.IsOpen || RainAnimating) return;
            if (_cozyStory != 0 || _classicPlace >= 0 || _game.ShopActive) ScenePause_Click(sender, e);
            else EnterScenes();
            return;
        }
        OpenLibrary(page);
    }

    private void OpenLibrary(int page)
    {
        if (page is not (1 or 2 or 4)) return;
        _changingPage = true;
        if (!_libraryOpen) {
            _returnTab = GameTabs.SelectedIndex is 1 or 2 or 4 ? 0 : GameTabs.SelectedIndex;
            LegacyShell.Children.Remove(GameTabs);
            LibraryHost.Content = GameTabs;
        }
        _libraryOpen = true;
        LegacyShell.Visibility = SceneShell.Visibility = Visibility.Collapsed;
        LibraryShell.Visibility = Visibility.Visible;
        GameTabs.SelectedIndex = page;
        CollectionNav.IsChecked = page == 1; MemoryNav.IsChecked = page == 2; HabitsNav.IsChecked = page == 4;
        _changingPage = false;
        Refresh();
    }

    private void CloseLibrary()
    {
        HomeNav.IsChecked = true;
        if (!_libraryOpen) return;
        _changingPage = true;
        LibraryHost.Content = null; LegacyShell.Children.Add(GameTabs);
        GameTabs.SelectedIndex = _returnTab;
        _libraryOpen = false; LibraryShell.Visibility = Visibility.Collapsed;
        SceneShell.Visibility = _sceneMode ? Visibility.Visible : Visibility.Collapsed;
        LegacyShell.Visibility = _sceneMode ? Visibility.Collapsed : Visibility.Visible;
        _changingPage = false;
        _shopSuggestAt = _clock.Elapsed.TotalSeconds + 12;
        Refresh();
    }

    private void RefreshLibrary()
    {
        if (!_libraryOpen) return;
        var page = GameTabs.SelectedIndex;
        LibraryTitle.Text = page == 1 ? "收藏与布置" : page == 2 ? "回忆册" : "我们的习惯";
        LibrarySubtitle.Text = page == 1 ? $"已收藏 {_game.Data.Memories.Select(m => m.Gift).Distinct().Count()} 件纪念物" : page == 2 ? $"一起走过的 {_game.Data.Memories.Count} 段日子" : "慢慢熟悉，慢慢靠近";
        LibraryArtwork.Source = _sceneArt[page == 2 ? 3 : 0];
        LibraryCaption.Text = page == 1 ? "留在小窝的故事" : page == 2 ? "那天，我们在一起" : _profile.Name + "和你的日常";
        LibraryStatus.Text = _sceneError.Length > 0 ? _sceneError : StatusText.Text;
        RefreshPlacementPreview();
        if (page == 2) PreviewStatus.Text = "脸很严肃，心很软。";
        if (page == 4) PreviewStatus.Text = "窗边的风、睡前的摸头、一起看过的小东西。";
    }

    private void PreviewGift(string gift)
    {
        _previewGift = gift;
        RefreshPlacementPreview();
    }

    private void RefreshPlacementPreview()
    {
        PlacementPreview.Children.Clear();
        var slot = Math.Clamp(SlotPicker.SelectedIndex, 0, 2);
        var placements = (string[])_game.Data.Placements.Clone();
        if (_previewGift != null) {
            for (var i = 0; i < placements.Length; i++) if (placements[i] == _previewGift) placements[i] = "";
            placements[slot] = _previewGift;
        }
        if (GameTabs.SelectedIndex == 1) {
            for (var i = 0; i < placements.Length; i++) {
                if (placements[i].Length == 0) continue;
                var gift = CreateGift(placements[i], 76);
                Canvas.SetLeft(gift, new double[] { 180, 660, 910 }[i]);
                Canvas.SetTop(gift, new double[] { 206, 200, 420 }[i]);
                if (_previewGift != null && i == slot) gift.Opacity = 0.65;
                PlacementPreview.Children.Add(gift);
            }
        }
        ConfirmPlacement.IsEnabled = CancelPlacement.IsEnabled = _previewGift != null;
        PreviewStatus.Text = _previewGift == null ? "已保存的布置" : _previewGift.Length == 0 ? $"待确认：收起{SlotNames[slot]}的纪念物" : $"待确认：{_previewGift} · {SlotNames[slot]}";
    }

    private void PreviewSlot_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) RefreshPlacementPreview();
    }
    private void RemovePreviewSlot_Click(object sender, RoutedEventArgs e) => PreviewGift("");
    private void CancelPlacement_Click(object sender, RoutedEventArgs e)
    {
        _previewGift = null; RefreshPlacementPreview();
    }
    private void ConfirmPlacement_Click(object sender, RoutedEventArgs e)
    {
        if (_previewGift == null) return;
        var gift = _previewGift; var slot = Math.Clamp(SlotPicker.SelectedIndex, 0, 2);
        if (!Act(() => _game.Place(gift, slot))) { RefreshLibrary(); return; }
        _previewGift = null; RefreshLibrary();
    }
    private void PreviousMemory_Click(object sender, RoutedEventArgs e) { _memoryPage = Math.Max(0, _memoryPage - 1); Refresh(); }
    private void NextMemory_Click(object sender, RoutedEventArgs e) { _memoryPage = Math.Min(Math.Max(0, _game.Data.Memories.Count - 1), _memoryPage + 1); Refresh(); }
}
