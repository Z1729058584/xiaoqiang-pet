using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class StoryWindow
{
    private int _agentUiRevision;

    private StoryAgentUiState GetAgentUiState()
    {
        var scene = CurrentAgentScene();
        var story = _cozyStory switch
        {
            1 => StoryGame.BellMemoryTitle,
            2 => StoryGame.RainTitle,
            _ when _classicPlace >= 0 => StoryGame.Episodes[ClassicEpisode].Title,
            _ when _libraryOpen => GameTabs.SelectedIndex == 2 ? "共同回忆" : "收藏与布置",
            _ => _game.Data.Chapters.Sum() == 9 ? "第一章已完成" : "日常生活"
        };
        var canNavigate = !_routine.Busy && !_dialogue.IsOpen && !RainAnimating && !_game.IsAway && !_game.VisitActive && !_game.ShopActive;
        var objective = !canNavigate ? "当前互动正在进行，请等画面停稳后再操作" : _game.Data.Chapters.Sum() == 9
            ? "主要故事已完成，可以重温场景或查看回忆"
            : "可以继续当前故事，或从地图选择已解锁地点";
        return new(scene, "正在浏览" + scene, story, objective, canNavigate, _agentUiRevision);
    }

    private string CurrentAgentScene()
    {
        if (_libraryOpen) return GameTabs.SelectedIndex switch { 1 => "收藏与布置", 2 => "回忆册", 4 => "我们的习惯", _ => "故事资料" };
        if (_cozyStory == 1) return _cozyReplay ? "铃铛小窝 · 重温" : "铃铛小窝";
        if (_cozyStory == 2) return _cozyReplay ? "雨夜小窝 · 重温" : "雨夜小窝";
        if (_classicPlace >= 0) return StoryGame.Places[_classicPlace] + (_classicFreeReplay || _classicReplay >= 0 ? " · 重温" : "");
        if (IsPersonalHome) return _profile.Name + "的家";
        if (_sceneMode) return SceneNames[Math.Clamp(_sceneRoom, 0, SceneNames.Length - 1)];
        return GameTabs.SelectedIndex switch
        {
            3 => "故事后续",
            5 => "寻找铃铛",
            6 => "雨夜故事",
            7 => "朋友来访",
            8 => "街角串门",
            _ => "小窝"
        };
    }

    private bool ExecuteAgentUiAction(string actionId)
    {
        if (!GetAgentUiState().CanNavigate) return false;
        switch (actionId)
        {
            case "ui:home":
                EnterScenes();
                break;
            case "ui:map":
                if (!_sceneMode) EnterScenes();
                OpenWorldMap();
                break;
            case "ui:memories":
                OpenLibrary(2);
                break;
            case "ui:replay-bell" when _game.Data.BellSearch.Completed:
                ReplayCozy(1);
                break;
            case "ui:replay-rain" when _game.RainCompleted:
                ReplayCozy(2);
                break;
            default:
                return false;
        }
        _agentUiRevision++;
        Activate();
        return true;
    }
}
