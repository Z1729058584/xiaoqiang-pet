using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class PetAgentToolService
{
    private const double ExplicitActionThreshold = 0.82;

    private static readonly Regex UrlRegex = new(
        @"https?://[^\s\""'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PathRegex = new(
        @"(?m)(?<path>[A-Za-z]:\\[^\r\n|]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ChatResourceService _resources;
    private readonly IReadOnlyList<PetVoiceCommand> _commands;
    private readonly PetCommandRouter _router = new();
    private readonly ChatBrowserService _browser;
    private readonly StoryAgentService _story = new();
    private bool _awaitingPath;

    public void ResetSession()
    {
        _awaitingPath = false;
        _browser.ResetSession();
        _resources.ResetSession();
    }

    public PetAgentToolService(ChatResourceService resources, IReadOnlyList<PetVoiceCommand> commands, ChatBrowserService? browser = null)
    {
        _resources = resources;
        _browser = browser ?? new ChatBrowserService();
        _commands = commands.Where(command => command.Name != "聊天").ToArray();
    }

    public async Task<AgentToolExecution?> TryExecuteExplicitActionAsync(
        string userInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Regex.IsMatch(userInput, @"秘密生活|故事养成|游戏状态|游戏任务|小强在游戏|雨夜故事|铃铛任务"))
        {
            var snapshot = _story.Observe();
            var authorized = snapshot.Actions.Where(a => StoryAgentService.ExplicitlyAuthorizes(userInput, a)).ToArray();
            if (authorized.Length == 1)
            {
                progress?.Report("正在核对并执行游戏动作……");
                return StoryExecution(authorized[0], _story.Execute(authorized[0].Id, snapshot.Revision));
            }
            return StoryObservation(snapshot, authorized.Length > 1 ? "你的要求对应多个动作，请从当前动作中明确选择一个。" : null);
        }
        if (ChatBrowserService.IsNonAction(userInput))
        {
            _awaitingPath = false;
            _browser.ResetSession();
            return null;
        }
        var awaitingPath = _awaitingPath;
        _awaitingPath = false;
        // Local paths are read-only resources, never shell launch targets.
        var hasPath = Regex.IsMatch(userInput, @"(?<![A-Za-z0-9])[A-Za-z]:[\\/]");
        if (hasPath) _browser.ResetSession();
        var browserResult = hasPath ? null : _browser.TryExecute(userInput, cancellationToken);
        if (browserResult is not null) return browserResult;
        var explicitRead = Regex.IsMatch(userInput.Trim(), @"^(?:(?:请|帮我|麻烦你|小强)[，,\s]*)*(?:读取|查看|访问|看看|打开|在|查找|搜索|找)");
        if (hasPath && awaitingPath || explicitRead && (hasPath || Regex.IsMatch(userInput, @"https?://", RegexOptions.IgnoreCase)))
        {
            var result = await InspectResourcesAsync(userInput, progress, cancellationToken);
            using var payload = JsonDocument.Parse(result.Output);
            var content = payload.RootElement.GetProperty("content").GetString() ?? string.Empty;
            if (content.Length > 12000) content = content[..12000] + "\n[展示已截断，请指定需要查看的部分]";
            return result with { Summary = result.Summary + "\n" + content };
        }
        if (!hasPath && Regex.IsMatch(userInput.Trim(), @"^(?:(?:请|帮我|麻烦你|小强)[，,\s]*)*(?:读取|查看|打开|看看)(?:一下|这个|我的)?(?:本地)?(?:文件|文件夹|文档)[。！!\s]*$"))
        {
            _awaitingPath = true;
            return AgentToolExecution.Failure("需要补充路径", "请提供要读取的文件或文件夹完整路径。");
        }
        if (ChatBrowserService.HasBrowserIntent(userInput)) return null;
        var match = _router.Match(userInput, _commands);
        if (match is null || match.Confidence < ExplicitActionThreshold) return null;

        progress?.Report($"正在执行：{match.Command.Name}");
        return await ExecuteCommandAsync(match.Command, cancellationToken);
    }

    public async Task<AgentToolExecution> ExecuteAsync(
        string name,
        string arguments,
        string currentUserInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ChatBrowserService.IsNonAction(currentUserInput))
            return AgentToolExecution.Failure(name, "用户本轮未授权执行，未读取资料或操作电脑。");
        return name switch
        {
            "browser_action" => _browser.ExecuteRequested(arguments, currentUserInput, cancellationToken),
            "inspect_user_resources" => await InspectResourcesAsync(currentUserInput, progress, cancellationToken),
            "execute_pet_action" => await ExecuteRequestedActionAsync(arguments, currentUserInput, progress, cancellationToken),
            "inspect_story_game" => StoryObservation(_story.Observe()),
            "execute_story_action" => ExecuteStoryAction(arguments, currentUserInput),
            _ => AgentToolExecution.Failure(name, "拒绝了未注册的工具。")
        };
    }

    private AgentToolExecution ExecuteStoryAction(string arguments, string currentUserInput)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            var id = json.RootElement.GetProperty("action_id").GetString() ?? "";
            var revision = json.RootElement.GetProperty("expected_revision").GetString() ?? "";
            var snapshot = _story.Observe();
            var action = snapshot.Actions.FirstOrDefault(a => a.Id == id);
            if (action is null || !StoryAgentService.ExplicitlyAuthorizes(currentUserInput, action))
                return AgentToolExecution.Failure("执行游戏动作", "用户当前原话没有明确授权这个可执行动作，未修改游戏存档。");
            if (revision != snapshot.Revision)
                return StoryObservation(snapshot, "游戏状态已经变化，请根据新状态重新确认动作。");
            return StoryExecution(action, _story.Execute(id, revision));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { return AgentToolExecution.Failure("执行游戏动作", "游戏动作参数无效：" + ex.Message); }
    }

    private static AgentToolExecution StoryObservation(StoryAgentSnapshot snapshot, string? note = null)
    {
        var available = snapshot.Actions.Count == 0 ? "当前没有可执行动作" : "可执行：" + string.Join("、", snapshot.Actions.Select(a => a.Name));
        var summary = $"当前活动：{snapshot.Activity}；目标：{snapshot.Objective}；{available}。" + (note is null ? "" : " " + note);
        return new("读取秘密生活状态", true, true, JsonSerializer.Serialize(new
        {
            success = true,
            revision = snapshot.Revision,
            game_title = snapshot.GameTitle,
            activity = snapshot.Activity,
            story = snapshot.Story,
            objective = snapshot.Objective,
            bond = snapshot.Bond,
            care = snapshot.Care,
            memories = snapshot.Memories,
            actions = snapshot.Actions.Select(a => new { action_id = a.Id, name = a.Name, description = a.Description, requires_confirmation = a.RequiresConfirmation }),
            note
        }), summary, [new AgentEvidence("游戏", snapshot.GameTitle, $"存档版本 {snapshot.Revision}")]);
    }

    private static AgentToolExecution StoryExecution(StoryAgentAction action, StoryActionResult result) => new(
        "执行游戏动作", result.Succeeded, true,
        JsonSerializer.Serialize(new { success = result.Succeeded, action_id = action.Id, result.Summary, revision = result.Snapshot.Revision, objective = result.Snapshot.Objective }),
        result.Summary, [new AgentEvidence("游戏动作", action.Name, $"存档版本 {result.Snapshot.Revision}")]);

    private async Task<AgentToolExecution> InspectResourcesAsync(
        string currentUserInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report("正在核对网页或本地资料……");
        var result = await _resources.ReadResourcesAsync(currentUserInput, progress, cancellationToken);
        var evidence = ExtractEvidence(result.Context);
        var succeeded = result.SucceededCount > 0;
        var output = JsonSerializer.Serialize(new
        {
            success = succeeded,
            status = result.Status,
            succeeded_count = result.SucceededCount,
            failed_count = result.FailedCount,
            content = result.Context
        });

        return new AgentToolExecution(
            "读取用户指定资料",
            succeeded,
            succeeded,
            output,
            result.Status,
            evidence);
    }

    private async Task<AgentToolExecution> ExecuteRequestedActionAsync(
        string arguments,
        string currentUserInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        string? requestedName;
        try
        {
            using var document = JsonDocument.Parse(arguments);
            requestedName = document.RootElement.TryGetProperty("action", out var action) &&
                            action.ValueKind == JsonValueKind.String
                ? action.GetString()
                : null;
        }
        catch (JsonException)
        {
            return AgentToolExecution.Failure("执行桌宠功能", "工具参数不是有效 JSON。");
        }

        var match = _router.Match(currentUserInput, _commands);
        if (match is null || match.Confidence < ExplicitActionThreshold ||
            !string.Equals(match.Command.Name, requestedName, StringComparison.Ordinal))
        {
            return AgentToolExecution.Failure("执行桌宠功能", "当前用户原话没有明确授权这个操作。");
        }

        progress?.Report($"正在执行：{match.Command.Name}");
        return await ExecuteCommandAsync(match.Command, cancellationToken);
    }

    private static async Task<AgentToolExecution> ExecuteCommandAsync(
        PetVoiceCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var message = await command.ExecuteAsync().WaitAsync(cancellationToken);
        var failed = Regex.IsMatch(message, @"失败|没找到|找不到|打不开|无法|不能|未运行", RegexOptions.IgnoreCase);
        var output = JsonSerializer.Serialize(new
        {
            success = !failed,
            action = command.Name,
            result = message
        });
        return new AgentToolExecution(
            command.Name,
            !failed,
            true,
            output,
            message,
            [new AgentEvidence("操作", command.Name, message)]);
    }

    private static IReadOnlyList<AgentEvidence> ExtractEvidence(string context)
    {
        var evidence = new List<AgentEvidence>();
        foreach (Match match in UrlRegex.Matches(context))
        {
            var value = match.Value.TrimEnd('.', ',', '。', '，', ')', '）', ']');
            evidence.Add(new AgentEvidence("网页", HostLabel(value), value));
        }

        foreach (Match match in PathRegex.Matches(context))
        {
            var value = match.Groups["path"].Value.Trim().TrimEnd('.', ',', '。', '，');
            evidence.Add(new AgentEvidence("文件", Path.GetFileName(value.TrimEnd('\\')), value));
        }

        return evidence
            .Where(item => item.Source.Length > 0)
            .DistinctBy(item => item.Source, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToArray();
    }

    private static string HostLabel(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri.Host : "网页来源";
}

public sealed record AgentToolExecution(
    string Name,
    bool Succeeded,
    bool Verified,
    string Output,
    string Summary,
    IReadOnlyList<AgentEvidence> Evidence)
{
    public static AgentToolExecution Failure(string name, string message) =>
        new(name, false, false, JsonSerializer.Serialize(new { success = false, error = message }), message, []);
}

public sealed record AgentEvidence(string Kind, string Label, string Source);

public sealed record AgentToolTrace(string Name, bool Succeeded, string Summary);
