using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using XiaoQiangPet.Models;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private readonly DispatcherTimer _nameTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private string _petSettingsPath = "";
    private DateTime _petSettingsStamp;
    private bool _syncingCompanion, _companionClosed;

    private void InitializeNaming(string root)
    {
        _petSettingsPath = Path.Combine(root, "settings.json");
        FollowPetName.IsChecked = string.IsNullOrEmpty(_game.Data.CustomGameTitle);
        CustomGameTitle.Text = _game.Data.CustomGameTitle;
        CustomGameTitle.IsEnabled = FollowPetName.IsChecked != true;
        ApplyGameTitle(); SyncPetName();
        _nameTimer.Tick += (_, _) => SyncPetName();
        _nameTimer.Start();
        Closed += (_, _) => { _companionClosed = true; _nameTimer.Stop(); };
    }
    private void ApplyGameTitle()
    {
        var name = string.IsNullOrEmpty(_game.Data.CustomGameTitle) ? _profile.Name + "的秘密生活" : _game.Data.CustomGameTitle;
        Title = name + " · 0.14 我的家";
        LegacyGameTitle.Text = SceneGameTitle.Text = name;
        GameTitleStatus.Text = "当前名称：" + name;
    }
    private async void SyncPetName()
    {
        if (_syncingCompanion || _companionClosed) return;
        _syncingCompanion = true;
        try {
            if (!File.Exists(_petSettingsPath)) return;
            var stamp = File.GetLastWriteTimeUtc(_petSettingsPath);
            if (stamp == _petSettingsStamp) return;
            using var json = JsonDocument.Parse(File.ReadAllText(_petSettingsPath));
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("Profile", out var profile) || profile.ValueKind != JsonValueKind.Object ||
                !profile.TryGetProperty("Name", out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString())) return;
            var current = new PetProfile { Name = name.GetString()! }; current.Normalize();
            if (_profile.Name != current.Name) {
                _profile.Name = current.Name;
                ApplyGameTitle();
                if (IsPersonalHome) RefreshPersonalHome();
            }
            if (!_fish) HomeTitle.Text = _profile.Name + "的小窝";
            if (_libraryOpen && GameTabs.SelectedIndex == 4) LibraryCaption.Text = _profile.Name + "和你的日常";
            if (json.RootElement.TryGetProperty("Settings", out var settings) && settings.ValueKind == JsonValueKind.Object &&
                settings.TryGetProperty("SkinId", out var skinId) && skinId.ValueKind == JsonValueKind.String) {
                var skin = Services.PetSkinService.Get(skinId.GetString());
                if (skin.Id != _skin.Id) {
                    // Defer the visual swap until an interaction has reached a stable point.
                    if (_routine.Busy || _dialogue.IsOpen || RainAnimating) return;
                    var sprites = await Task.Run(() => Services.PetSpriteLoader.Load(skin));
                    if (_companionClosed || _routine.Busy || _dialogue.IsOpen || RainAnimating) return;
                    _images.Clear();
                    foreach (var frame in sprites.Images) _images.Add(frame.Key, frame.Value);
                    _frameScales = sprites.FrameScales;
                    _skin = skin; _lastFrame = null;
                    PetImage.Source = _images[_skin.Animations[PetState.Idle][0]];
                }
            }
            _petSettingsStamp = stamp;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NotSupportedException) {
            // Keep the last valid name while the desktop pet replaces its settings file.
        }
        finally { _syncingCompanion = false; }
    }
    private void FollowPetName_Click(object sender, RoutedEventArgs e) => CustomGameTitle.IsEnabled = FollowPetName.IsChecked != true;
    private void SaveGameTitle_Click(object sender, RoutedEventArgs e)
    {
        var title = FollowPetName.IsChecked == true ? "" : Services.StoryGame.NormalizeGameTitle(CustomGameTitle.Text);
        if (FollowPetName.IsChecked != true && title.Length == 0) { GameTitleStatus.Text = "请输入游戏名称，或选择跟随桌宠名字。"; return; }
        if (!Act(() => _game.SetGameTitle(title))) { GameTitleStatus.Text = "名称保存失败，请重试。"; return; }
        CustomGameTitle.Text = title; ApplyGameTitle();
    }
}
