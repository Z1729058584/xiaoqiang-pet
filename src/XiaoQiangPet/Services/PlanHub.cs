using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public static class PlanHub
{
    public static PlanStore Store { get; } = new();
    public static event Action<string>? Notification;
    private static readonly DispatcherTimer Timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private static bool _started, _checking;
    private static PlanWindow? _window;
    public static string LastNotice { get; private set; } = "计划提醒在小强运行时生效";
    public static void Start()
    {
        if (_started) return;
        _started = true;
        Timer.Tick += async (_, _) => await CheckAsync();
        Timer.Start();
        _ = CheckAsync();
    }
    public static void Stop() => Timer.Stop();
    private static async Task CheckAsync()
    {
        if (_checking || Notification is null) return;
        _checking = true;
        try
        {
            var due = await Task.Run(() => Store.ClaimReminders(DateTime.Now));
            if (due.Count > 0)
            {
                LastNotice = $"有 {due.Count} 项计划到时间了（含错过的提醒）：{string.Join("、", due.Take(2).Select(e => e.Title))}";
                Notification?.Invoke(LastNotice);
            }
        }
        catch (Exception ex)
        {
            var message = "计划提醒暂不可用：" + ex.Message;
            if (LastNotice != message) { LastNotice = message; Notification?.Invoke(message); }
        }
        finally { _checking = false; }
    }
    public static void Open(string? draft = null)
    {
        if (_window is null)
        {
            _window = new PlanWindow();
            _window.Closed += (_, _) => _window = null;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        if (draft is not null) _window.OpenDraft(draft);
    }
    public static bool IsPlanRequest(string input) => input.Length <= 4000 && Regex.IsMatch(input,
        @"(?:记|建|添|安排|制定|规划|设置).{0,12}(?:计划|待办|日程)|(?:提醒我|每天提醒)|^(?:明天|后天|今天|每天).{0,30}(?:点|时|:|：)|^(?:日常计划|今日计划|我的计划|打开计划)$");

    public static PlanDraft DraftFromText(string text, DateTime now)
    {
        var date = now.Date.AddDays(text.Contains("后天") ? 2 : text.Contains("明天") ? 1 : 0);
        var time = Regex.Match(text, @"(?<!\d)([01]?\d|2[0-3])[:：]([0-5]\d)(?!\d)");
        var hour = Regex.Match(text, @"(?<!\d)([01]?\d|2[0-3])点(半|[0-5]?\d分)?");
        var due = date.AddHours(9);
        if (time.Success) due = date.AddHours(int.Parse(time.Groups[1].Value)).AddMinutes(int.Parse(time.Groups[2].Value));
        else if (hour.Success)
        {
            var h = int.Parse(hour.Groups[1].Value);
            if ((text.Contains("下午") || text.Contains("晚上")) && h < 12) h += 12;
            var m = hour.Groups[2].Value == "半" ? 30 : int.TryParse(hour.Groups[2].Value.TrimEnd('分'), out var n) ? n : 0;
            due = date.AddHours(h).AddMinutes(m);
        }
        return new PlanDraft(text.Length > 200 ? text[..200] : text, due, text.Contains("每天") || text.Contains("每日"), true, 30, []);
    }
}
