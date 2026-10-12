using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class AgentCenterWindow : Window
{
    private readonly StoryAgentService _story = new();
    private readonly PetGalleryService _gallery = new();
    private readonly CredentialService _credentials;
    private readonly PetProfile _profile;
    private readonly string _skinId;
    private readonly Action _openStory;
    private readonly DispatcherTimer _monitor = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private StoryAgentSnapshot? _snapshot;
    private CancellationTokenSource? _gameAi;
    private bool _refreshing;

    public AgentCenterWindow(CredentialService credentials, PetProfile profile, string skinId, Action openStory)
    {
        InitializeComponent();
        _credentials = credentials; _profile = profile.Clone(); _skinId = skinId; _openStory = openStory;
        LoadGallery();
        _monitor.Tick += async (_, _) => await RefreshGameAsync(silent: true);
        Loaded += async (_, _) => { await RefreshGameAsync(); _monitor.Start(); };
        Closed += (_, _) => { _monitor.Stop(); _gameAi?.Cancel(); };
    }

    private async Task RefreshGameAsync(bool silent = false)
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var snapshot = await Task.Run(_story.Observe);
            if (_snapshot?.Revision == snapshot.Revision && silent) return;
            var selected = (ActionList.SelectedItem as StoryAgentAction)?.Id;
            _snapshot = snapshot;
            GameStateText.Text = $"{snapshot.GameTitle}\n当前场景：{snapshot.Scene}\n当前活动：{snapshot.Activity}\n故事：{snapshot.Story}\n当前目标：{snapshot.Objective}\n经典章节 {snapshot.ClassicCompleted}/{snapshot.ClassicTotal} · 羁绊 {snapshot.Bond} · 勇气 {snapshot.Care}/3 · 回忆 {snapshot.Memories}";
            var actions = snapshot.GameWindowOpen ? snapshot.Actions : snapshot.Actions.Prepend(new StoryAgentAction("ui:open-game", "打开秘密生活", "打开游戏窗口后可查看真实场景并执行重温、地图和回忆操作")).ToArray();
            ActionList.ItemsSource = actions;
            ActionList.SelectedItem = actions.FirstOrDefault(a => a.Id == selected) ?? actions.FirstOrDefault();
            var logs = await Task.Run(() => _story.ReadLogs(20));
            GameLogText.Text = logs.Count == 0 ? "还没有 Agent 执行记录。" : string.Join("\n\n", logs.Reverse().Select(l => $"{l.At:MM-dd HH:mm:ss}  {l.ActionName}\n{l.Summary}"));
            if (!silent) AgentStatus.Text = $"游戏状态已核对 · {snapshot.ReadAt:HH:mm:ss}";
        }
        catch (Exception ex) { AgentStatus.Text = "游戏状态读取失败：" + ex.Message; }
        finally { _refreshing = false; }
    }

    private async void RefreshGame_Click(object sender, RoutedEventArgs e) => await RefreshGameAsync();
    private void OpenGame_Click(object sender, RoutedEventArgs e) => _openStory();
    private void Action_Changed(object sender, SelectionChangedEventArgs e)
    {
        var action = ActionList.SelectedItem as StoryAgentAction;
        SelectedActionText.Text = action is null ? "请选择当前可执行动作" : $"{action.Name}\n{action.Description}" + (action.RequiresConfirmation ? "\n此动作会推进故事或消耗资源，执行前需要确认。" : "");
        ExecuteActionButton.IsEnabled = action is not null && _gameAi is null;
    }
    private async void ExecuteAction_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null || ActionList.SelectedItem is not StoryAgentAction action) return;
        if (action.Id == "ui:open-game")
        {
            _openStory();
            AgentStatus.Text = "已打开游戏，正在同步真实场景…";
            await Task.Delay(350);
            await RefreshGameAsync();
            return;
        }
        if (action.RequiresConfirmation && MessageBox.Show(this, $"确认执行“{action.Name}”？\n\n{action.Description}", "确认游戏动作", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        ExecuteActionButton.IsEnabled = false;
        try
        {
            var result = await Task.Run(() => _story.Execute(action.Id, _snapshot.Revision));
            AgentStatus.Text = result.Summary;
            await RefreshGameAsync();
        }
        finally { ExecuteActionButton.IsEnabled = ActionList.SelectedItem is StoryAgentAction; }
    }
    private async void SuggestGame_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is null || _gameAi is not null) return;
        if (GameAiConsent.IsChecked != true) { AgentStatus.Text = "请先确认发送游戏状态授权。"; return; }
        var key = _credentials.ReadApiKey();
        if (string.IsNullOrWhiteSpace(key)) { AgentStatus.Text = "请先在设置中配置 DeepSeek API Key。"; return; }
        _gameAi = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        SuggestGameButton.IsEnabled = ExecuteActionButton.IsEnabled = false; CancelGameAiButton.IsEnabled = true;
        var revision = _snapshot.Revision;
        try
        {
            AgentStatus.Text = "正在根据真实游戏状态规划，尚未执行…";
            var plan = await new DeepSeekService().SuggestStoryPlanAsync(key, _snapshot, _gameAi.Token);
            if (_snapshot?.Revision != revision) { GamePlanText.Text = "游戏状态已变化，这份计划已失效，请重新生成。"; return; }
            GamePlanText.Text = plan.Length == 0 ? "当前没有可执行动作。" : string.Join("\n", plan.Select((p, i) => $"{i + 1}. {_snapshot.Actions.Single(a => a.Id == p.ActionId).Name}：{p.Reason}"));
            AgentStatus.Text = "行动计划已生成。它只是建议，请从左侧选择并确认执行。";
        }
        catch (OperationCanceledException) { AgentStatus.Text = "行动规划已停止或超时。"; }
        catch (Exception ex) { AgentStatus.Text = "行动规划失败：" + ex.Message; }
        finally { _gameAi?.Dispose(); _gameAi = null; SuggestGameButton.IsEnabled = true; CancelGameAiButton.IsEnabled = false; ExecuteActionButton.IsEnabled = ActionList.SelectedItem is StoryAgentAction; }
    }
    private void CancelGameAi_Click(object sender, RoutedEventArgs e) => _gameAi?.Cancel();

    private void LoadGallery()
    {
        var items = _gallery.ForSkin(_skinId);
        GalleryList.ItemsSource = items;
        GalleryList.SelectedItem = items.FirstOrDefault();
    }

    private void Gallery_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GalleryList.SelectedItem is not PetGalleryItem item) return;
        GalleryPreview.Source = item.Image;
        GalleryTitle.Text = item.Title;
        GalleryCaption.Text = item.Caption;
    }
}
