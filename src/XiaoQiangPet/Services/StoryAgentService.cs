using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class StoryAgentService
{
    private static readonly object Gate = new();
    private static StoryGame? _activeGame;
    private static Action? _activeRefresh;
    private static Func<Func<StoryAgentSnapshot>, StoryAgentSnapshot>? _activeObserve;
    private static Func<Func<StoryActionResult>, StoryActionResult>? _activeExecute;
    private static Func<StoryAgentUiState>? _activeUiState;
    private static Func<string, bool>? _activeUiExecute;
    private readonly string _root;
    private readonly string _path;
    private readonly string _logPath;

    public StoryAgentService(string? root = null)
    {
        _root = root ?? Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet");
        _path = Path.Combine(_root, "secret-life-v1.json");
        _logPath = Path.Combine(_root, "story-agent-log.jsonl");
    }

    public static IDisposable RegisterActive(StoryGame game, Action refresh,
        Func<Func<StoryAgentSnapshot>, StoryAgentSnapshot> observeOnOwner,
        Func<Func<StoryActionResult>, StoryActionResult> executeOnOwner,
        Func<StoryAgentUiState>? uiState = null,
        Func<string, bool>? uiExecute = null)
    {
        lock (Gate) { _activeGame = game; _activeRefresh = refresh; _activeObserve = observeOnOwner; _activeExecute = executeOnOwner; _activeUiState = uiState; _activeUiExecute = uiExecute; }
        return new Registration(game);
    }

    private sealed class Registration(StoryGame game) : IDisposable
    {
        public void Dispose()
        {
            lock (Gate) if (ReferenceEquals(_activeGame, game)) { _activeGame = null; _activeRefresh = null; _activeObserve = null; _activeExecute = null; _activeUiState = null; _activeUiExecute = null; }
        }
    }

    public StoryAgentSnapshot Observe()
    {
        StoryGame? game; Func<Func<StoryAgentSnapshot>, StoryAgentSnapshot>? invoke; Func<StoryAgentUiState>? uiState;
        lock (Gate) { game = _activeGame; invoke = _activeObserve; uiState = _activeUiState; }
        if (game is not null && invoke is not null) return invoke(() => Snapshot(game, uiState?.Invoke()));
        EnsureSaveReadable();
        return Snapshot(new StoryGame(_path));
    }

    public StoryActionResult Execute(string actionId, string expectedRevision)
    {
        StoryGame? active; Action? refresh; Func<Func<StoryActionResult>, StoryActionResult>? invoke; Func<StoryAgentUiState>? uiState; Func<string, bool>? uiExecute;
        lock (Gate) { active = _activeGame; refresh = _activeRefresh; invoke = _activeExecute; uiState = _activeUiState; uiExecute = _activeUiExecute; }
        if (active is not null && invoke is not null)
            return invoke(() => ExecuteLocked(active, actionId, expectedRevision, refresh, uiState, uiExecute));
        using var windowLock = new Mutex(false, "XiaoQiangPet.SecretLife.WindowLock" + StoryGame.InstanceSuffix);
        var owns = false;
        try
        {
            try { owns = windowLock.WaitOne(0); } catch (AbandonedMutexException) { owns = true; }
            if (!owns) return Failure(actionId, "《秘密生活》正在另一个进程运行。请从那个窗口打开 Agent 中心，未修改存档。", Observe());
            EnsureSaveReadable();
            return ExecuteLocked(new StoryGame(_path), actionId, expectedRevision, null);
        }
        finally { if (owns) windowLock.ReleaseMutex(); }
    }

    private StoryActionResult ExecuteLocked(StoryGame game, string actionId, string expectedRevision, Action? refresh,
        Func<StoryAgentUiState>? uiState = null, Func<string, bool>? uiExecute = null)
    {
        var before = Snapshot(game, uiState?.Invoke());
        if (!string.Equals(before.Revision, expectedRevision, StringComparison.Ordinal))
            return Failure(actionId, "游戏状态已经变化，请刷新后重新确认。", before);
        var action = before.Actions.FirstOrDefault(a => a.Id == actionId);
        if (action is null) return Failure(actionId, "当前状态不允许这个动作，未修改存档。", before);
        try
        {
            var uiPerformed = actionId.StartsWith("ui:", StringComparison.Ordinal) && uiExecute?.Invoke(actionId) == true;
            if (!actionId.StartsWith("ui:", StringComparison.Ordinal)) Apply(game, actionId);
            else if (!uiPerformed) throw new InvalidOperationException("当前画面暂时不能执行这个操作。");
            var after = Snapshot(game, uiState?.Invoke());
            var changed = after.Revision != before.Revision;
            var succeeded = changed || uiPerformed;
            var summary = uiPerformed ? $"已执行：{action.Name}。游戏画面已核对。" : changed ? $"已执行：{action.Name}。游戏存档已验证更新。" : $"动作“{action.Name}”没有改变游戏状态。";
            var result = new StoryActionResult(succeeded, summary, after);
            WriteLog(new(DateTimeOffset.Now, action.Id, action.Name, succeeded, before.Revision, after.Revision, summary));
            if (succeeded) refresh?.Invoke();
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            var current = Snapshot(game);
            var summary = "执行失败：" + ex.Message;
            WriteLog(new(DateTimeOffset.Now, action.Id, action.Name, false, before.Revision, current.Revision, summary));
            return new(false, summary, current);
        }
    }

    private static void Apply(StoryGame game, string id)
    {
        var now = DateTimeOffset.UtcNow;
        if (id == "care") game.Care();
        else if (id.StartsWith("depart:") && int.TryParse(id[7..], out var place)) game.Depart(place, now);
        else if (id == "resolve:a") game.Resolve(true, now);
        else if (id == "resolve:b") game.Resolve(false, now);
        else if (id == "rain:start") game.StartRain();
        else if (id == "rain:continue") ContinueRain(game, now);
        else if (id.StartsWith("rain:") && Enum.TryParse<RainChoice>(id[5..], true, out var rain)) game.RecordRainInteraction(rain);
        else if (id == "rain:finish") game.AdvanceRain(2, game.Data.Rain.Choice, now);
        else if (id == "bell:start") game.StartBellSearch();
        else if (id.StartsWith("bell:inspect:") && Enum.TryParse<SearchSpot>(id[13..], true, out var spot)) game.InspectBell(spot);
        else if (id == "bell:pickup") game.PickUpBell();
        else if (id.StartsWith("bell:finish:") && int.TryParse(id[12..], out var slot)) game.FinishBellSearch(slot, now);
        else if (id == "visit:start") game.StartVisit();
        else if (id == "shop:start") game.StartShop();
        else throw new InvalidOperationException("未注册的游戏动作。");
    }

    private static void ContinueRain(StoryGame game, DateTimeOffset now)
    {
        game.PrepareRainScene();
        game.AdvanceRain(0, null, now);
    }

    private static StoryAgentSnapshot Snapshot(StoryGame game, StoryAgentUiState? ui = null)
    {
        var data = game.Data;
        var actions = Actions(game, ui);
        var activity = ui?.Activity ?? (game.BellActive ? "寻找铃铛" : game.VisitActive ? "朋友来做客" : game.ShopActive ? StoryGame.ShopTitle :
            data.Destination is int p ? $"前往{StoryGame.Places[p]}" : data.Rain.Started && !game.RainCompleted ? StoryGame.RainTitle : "在小窝");
        var story = ui?.Story ?? game.Current?.Title ?? (game.BellUnfinished ? StoryGame.BellMemoryTitle : data.Rain.Started && !game.RainCompleted ? StoryGame.RainTitle : data.Chapters.Sum() == 9 ? "第一章已完成" : "日常生活");
        var objective = ui?.Objective ?? Objective(game);
        var revisionSource = JsonSerializer.Serialize(data) + (ui is null ? "" : $"|{ui.Scene}|{ui.Revision}");
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revisionSource)))[..16];
        return new(revision, string.IsNullOrWhiteSpace(data.CustomGameTitle) ? "秘密生活" : data.CustomGameTitle,
            activity, story, objective, data.Bond, data.Care, data.Memories.Count,
            data.Chapters.Sum(), 9, ui is not null, ui?.Scene ?? "游戏窗口未打开",
            data.Memories.Select(m => m.Gift).Distinct().ToArray(), actions, DateTimeOffset.Now);
    }

    private static IReadOnlyList<StoryAgentAction> Actions(StoryGame game, StoryAgentUiState? ui = null)
    {
        var d = game.Data;
        var result = new List<StoryAgentAction>();
        if (!game.IsAway && !game.BellActive && !game.VisitActive && d.Care < 3)
            result.Add(new("care", "陪伴小强", "增加一次出门勇气"));
        if (!game.IsAway && !game.BellActive && !game.VisitActive && d.Care > 0)
            for (var i = 0; i < 3; i++) if (game.Unlocked(i) && d.Chapters[i] < 3) result.Add(new($"depart:{i}", $"前往{StoryGame.Places[i]}", "消耗一次出门勇气并开始故事", true));
        if (game.Current is { } episode && d.ReturnAt <= DateTimeOffset.UtcNow)
        {
            result.Add(new("resolve:a", episode.A, "选择故事分支 A", true));
            result.Add(new("resolve:b", episode.B, "选择故事分支 B", true));
        }
        if (game.CanStartRain) result.Add(new("rain:start", "开始雨夜故事", "进入《你给我留的灯》", true));
        if (d.Rain is { Started: true, Step: 0 } && !game.IsAway && !game.BellActive && !game.VisitActive)
            result.Add(new("rain:continue", "打开门迎接小强", "继续雨夜故事，进入场景互动", true));
        if (d.Rain is { Started: true, Step: 1 } && !game.IsAway && !game.BellActive && !game.VisitActive)
        {
            if (d.Rain.Wipes < 3) result.Add(new("rain:care", "擦干湿毛", $"擦拭进度 {d.Rain.Wipes}/3"));
            if (d.Rain.LetterStage < 2) result.Add(new("rain:letter", "翻看纸条", $"纸条进度 {d.Rain.LetterStage}/2"));
            if (!d.Rain.SatTogether) result.Add(new("rain:company", "窗边陪伴", "完成一次安静陪伴"));
        }
        if (d.Rain is { Started: true, Step: 2 }) result.Add(new("rain:finish", "收好雨夜纪念", "结束故事并领取对应纪念物", true));
        if (game.CanStartBell) result.Add(new("bell:start", "开始寻找铃铛", "开启寻找任务", true));
        if (game.BellActive && !d.BellSearch.Found)
        {
            for (var i = 0; i < 3; i++) if (!d.BellSearch.Checked[i]) result.Add(new($"bell:inspect:{(SearchSpot)i}", $"查看{StoryGame.SearchSpotNames[i]}", "记录真实搜索线索"));
            if (d.BellSearch.Revealed) result.Add(new("bell:pickup", "拾起铃铛", "找到并拾起铃铛"));
        }
        if (game.BellActive && d.BellSearch.Found)
            for (var i = 0; i < 3; i++) result.Add(new($"bell:finish:{i}", $"挂在{new[] { "窗边", "展示台", "窝边" }[i]}", "完成寻找铃铛", true));
        if (game.CanStartVisit) result.Add(new("visit:start", "开始朋友来访", "开启来访故事，后续细节在游戏中完成", true));
        if (game.CanStartShop) result.Add(new("shop:start", "开始街角串门", "开启串门故事，后续细节在游戏中完成", true));
        if (ui?.CanNavigate == true)
        {
            result.Add(new("ui:home", "回到小窝", "切换到小窝场景，不改写故事进度"));
            result.Add(new("ui:map", "打开小巷地图", "查看鱼店、屋顶和花园，可自由重温已完成章节"));
            result.Add(new("ui:memories", "查看回忆册", $"打开已经收集的 {d.Memories.Count} 条回忆"));
            if (d.BellSearch.Completed) result.Add(new("ui:replay-bell", "重温找铃铛", "以重温模式进入故事，不改写原结局"));
            if (game.RainCompleted) result.Add(new("ui:replay-rain", "重温雨夜", "以重温模式进入《你给我留的灯》，不改写原结局"));
        }
        return result;
    }

    private static string Objective(StoryGame game)
    {
        var d = game.Data;
        if (game.Current is { } current && d.ReturnAt <= DateTimeOffset.UtcNow) return $"为《{current.Title}》选择一个故事分支";
        if (d.Destination is int p) return $"等待从{StoryGame.Places[p]}回来";
        if (game.BellActive) return game.BellHint;
        if (d.Rain is { Started: true, Step: 1 }) return $"擦拭 {d.Rain.Wipes}/3，纸条 {d.Rain.LetterStage}/2，窗边陪伴 {(d.Rain.SatTogether ? "已完成" : "未完成")}";
        if (d.Rain is { Started: true, Step: 0 }) return "打开门迎接淋雨回来的小强";
        if (d.Rain is { Started: true, Step: 2 }) return "收好雨夜纪念，完成故事";
        if (d.Chapters.Sum() == 9 && game.RainCompleted && d.BellSearch.Completed)
            return "主要故事已完成，可以从地图或回忆册重温共同经历";
        return game.Data.Care == 0 ? "先陪伴小强，准备一次出门勇气" : "选择一项当前可执行的活动";
    }

    public IReadOnlyList<StoryAgentLog> ReadLogs(int count = 50)
    {
        if (!File.Exists(_logPath)) return [];
        return File.ReadLines(_logPath).TakeLast(Math.Clamp(count, 1, 200))
            .Select(line => { try { return JsonSerializer.Deserialize<StoryAgentLog>(line); } catch { return null; } })
            .Where(x => x != null).Cast<StoryAgentLog>().ToArray();
    }

    private void WriteLog(StoryAgentLog log)
    {
        Directory.CreateDirectory(_root);
        File.AppendAllText(_logPath, JsonSerializer.Serialize(log) + Environment.NewLine, Encoding.UTF8);
    }

    private void EnsureSaveReadable()
    {
        if (!File.Exists(_path)) return;
        try
        {
            if (JsonSerializer.Deserialize<StorySave>(File.ReadAllText(_path)) is null) throw new JsonException("存档为空");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { throw new InvalidDataException("游戏存档无法验证，Agent 已停止以防覆盖原文件：" + ex.Message, ex); }
    }

    private static StoryActionResult Failure(string actionId, string message, StoryAgentSnapshot snapshot) => new(false, message, snapshot);

    public static bool ExplicitlyAuthorizes(string input, StoryAgentAction action)
    {
        if (!Regex.IsMatch(input, @"帮我|让小强|执行|开始|去|擦|翻|陪|找|查看|拾|挂|完成")) return false;
        return action.Id switch
        {
            "care" => Regex.IsMatch(input, @"陪伴|摸|勇气|照顾"),
            _ when action.Id.StartsWith("depart:") => input.Contains(action.Name[2..], StringComparison.Ordinal),
            "rain:care" => Regex.IsMatch(input, @"擦|湿毛|毛巾"),
            "rain:letter" => Regex.IsMatch(input, @"纸条|信"),
            "rain:company" => Regex.IsMatch(input, @"窗边|陪伴|陪它"),
            "rain:start" or "rain:finish" => input.Contains("雨夜", StringComparison.Ordinal),
            "ui:home" => Regex.IsMatch(input, @"回.*小窝|回家"),
            "ui:map" => Regex.IsMatch(input, @"地图|去哪|场景"),
            "ui:memories" => Regex.IsMatch(input, @"回忆|收藏"),
            "ui:replay-rain" => Regex.IsMatch(input, @"重温|再看|再玩") && input.Contains("雨夜", StringComparison.Ordinal),
            "ui:replay-bell" => Regex.IsMatch(input, @"重温|再看|再玩") && input.Contains("铃铛", StringComparison.Ordinal),
            _ when action.Id.StartsWith("bell:") => Regex.IsMatch(input, @"铃铛|窗台|纸箱|沙发"),
            _ => input.Contains(action.Name, StringComparison.Ordinal)
        };
    }
}
