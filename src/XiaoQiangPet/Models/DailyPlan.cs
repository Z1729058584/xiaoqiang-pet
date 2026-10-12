namespace XiaoQiangPet.Models;

public sealed record PlanDraft(string Title, DateTime Start, bool Daily, bool Remind, int Minutes, string[] Steps);
public sealed record PlanTemplate(string Id, PlanDraft Draft, DateTime GeneratedThrough, bool Archived = false);
public sealed record PlanStep(string Title, bool Done = false);
public sealed record PlanEntry(string Id, string PlanId, string Title, DateTime Due, string Status,
    int Minutes, PlanStep[] Steps, bool Remind, DateTime? NextReminder, int Revision = 0)
{
    public string StatusLabel => Status switch { "running" => "进行中", "paused" => "已暂停", "done" => "已完成", "skipped" => "已跳过", _ => "待开始" };
    public string DueLabel => Due.ToString("MM-dd HH:mm");
    public string ProgressLabel => $"{Steps.Count(s => s.Done)}/{Steps.Length}";
}
public sealed record PlanLog(string EntryId, string Action, string Note, DateTimeOffset At);
