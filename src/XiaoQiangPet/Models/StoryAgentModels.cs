namespace XiaoQiangPet.Models;

public sealed record StoryAgentAction(string Id, string Name, string Description, bool RequiresConfirmation = false);

public sealed record StoryAgentSnapshot(
    string Revision,
    string GameTitle,
    string Activity,
    string Story,
    string Objective,
    int Bond,
    int Care,
    int Memories,
    int ClassicCompleted,
    int ClassicTotal,
    bool GameWindowOpen,
    string Scene,
    IReadOnlyList<string> Inventory,
    IReadOnlyList<StoryAgentAction> Actions,
    DateTimeOffset ReadAt);

public sealed record StoryActionResult(bool Succeeded, string Summary, StoryAgentSnapshot Snapshot);

public sealed record StoryAgentLog(DateTimeOffset At, string ActionId, string ActionName, bool Succeeded,
    string BeforeRevision, string AfterRevision, string Summary);

public sealed record StoryPlanStep(string ActionId, string Reason);

public sealed record StoryAgentUiState(
    string Scene,
    string Activity,
    string Story,
    string Objective,
    bool CanNavigate,
    int Revision);
