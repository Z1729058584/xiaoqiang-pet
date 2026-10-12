using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using XiaoQiangPet;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

internal static class Program
{
    private static int _count;
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); _count++; }
    static void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException) { Check(true, name); return; } throw new Exception("not rejected: " + name); }
    [STAThread]
    static void Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "XiaoQiangPlans-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("XIAOQIANG_DATA_DIR", root);
        try
        {
            var store = new PlanStore(root);
            var day = DateTime.Today.AddDays(-3).AddHours(9);
            var plan = store.Create(new PlanDraft("整理测试资料", day, true, true, 30, ["列出资料", "核对结果"]));
            var items = store.List(day);
            Check(items.Count == 1 && items[0].Steps.Length == 2, "create plan and steps atomically");
            var entry = items[0];
            store.Change(entry.Id, entry.Revision, "start", "开始整理", day);
            var reopened = new PlanStore(root);
            entry = reopened.List(day).Single();
            Check(entry.Status == "running" && reopened.History(entry.Id).Count == 2, "restart retains running state and log");
            Reject(() => store.Change(entry.Id, 0, "pause", "", day), "stale concurrent revision rejected");
            Reject(() => store.Change(entry.Id, entry.Revision, "complete", "", day), "cannot complete unfinished steps");
            store.Change(entry.Id, entry.Revision, "pause", "稍后继续", day);
            entry = store.List(day).Single();
            Check(entry.Status == "paused", "pause persists");
            store.Change(entry.Id, entry.Revision, "step", "", day, step: 0);
            entry = store.List(day).Single();
            Check(entry.Steps[0].Done && !entry.Steps[1].Done, "step confirmation persists independently");
            store.Change(entry.Id, entry.Revision, "step", "", day, step: 1);
            entry = store.List(day).Single();
            store.Change(entry.Id, entry.Revision, "complete", "用户核对完成", day);
            entry = store.List(day).Single();
            Check(entry.Status == "done", "explicit completion after all steps");
            Reject(() => store.Change(entry.Id, entry.Revision, "start", "", day), "terminal entry cannot restart silently");
            items = reopened.List(day.AddDays(3));
            Check(items.Count == 4 && items[0].Status == "done" && items.Skip(1).All(e => e.Status == "pending"), "missed calendar days retained without overwriting history");
            Check(reopened.List(day.AddDays(3)).Count == 4, "repeat scan does not duplicate instances");
            var due = reopened.ClaimReminders(day.AddDays(3));
            Check(due.Count == 3, "missed reminders collected for aggregate notice");
            Check(new PlanStore(root).ClaimReminders(day.AddDays(3)).Count == 0, "reminder dedup survives restart");
            entry = reopened.List(day.AddDays(3)).Last();
            reopened.Change(entry.Id, entry.Revision, "snooze", "", day.AddDays(3));
            Check(store.ClaimReminders(day.AddDays(3).AddMinutes(14)).Count == 0, "snooze not early");
            Check(store.ClaimReminders(day.AddDays(3).AddMinutes(15)).Count == 1, "snooze fires at threshold");
            entry = store.List(day.AddDays(3)).Last();
            store.Change(entry.Id, entry.Revision, "postpone", "需要补充资料", day.AddDays(3), day.AddDays(5));
            Check(store.List(day.AddDays(3)).Single(e => e.Id == entry.Id).Due == day.AddDays(5), "postpone preserves occurrence identity");
            store.Archive(plan, day.AddDays(3));
            Check(store.List(day.AddDays(10)).Count == 4, "stop recurrence retains existing tasks without generating more");
            entry = store.List(day.AddDays(3)).Single(e => e.Id == entry.Id);
            store.Change(entry.Id, entry.Revision, "skip", "本次取消", day.AddDays(3));
            Check(store.ClaimReminders(day.AddDays(10)).Count == 0, "completed and skipped tasks never remind");
            var before = store.List(day).Count;
            Reject(() => store.Create(new PlanDraft("", day, false, true, 30, [])), "invalid plan blocked");
            Check(store.List(day).Count == before, "validation failure leaves database unchanged");
            var backup = Path.Combine(root, "snapshot.db"); store.Backup(backup);
            Reject(() => store.Backup(backup), "backup does not overwrite existing file");
            var restored = new PlanStore(Path.Combine(root, "restore"));
            Directory.CreateDirectory(Path.GetDirectoryName(restored.DatabasePath)!);
            File.Copy(backup, restored.DatabasePath);
            Check(restored.List(day).Count == 4 && restored.History(entry.Id).Count >= 5, "SQLite backup restores tasks and execution log");
            var export = Path.Combine(root, "snapshot.json"); store.Export(export, day);
            using (var json = JsonDocument.Parse(File.ReadAllText(export))) Check(json.RootElement.GetProperty("Entries").GetArrayLength() == 4 && json.RootElement.GetProperty("Logs").GetArrayLength() > 4, "JSON export includes entries and logs");
            Reject(() => store.Export(export, day), "export never silently overwrites");
            var concurrentRoot = Path.Combine(root, "concurrent");
            var concurrent = new PlanStore(concurrentRoot);
            concurrent.Create(new PlanDraft("提醒", day, false, true, 5, []));
            var claims = Task.WhenAll(Task.Run(() => new PlanStore(concurrentRoot).ClaimReminders(day)), Task.Run(() => new PlanStore(concurrentRoot).ClaimReminders(day))).GetAwaiter().GetResult();
            Check(claims.Sum(c => c.Count) == 1, "two processes' store connections cannot claim reminder twice");
            var muted = new PlanStore(Path.Combine(root, "muted"));
            muted.Create(new PlanDraft("不提醒", day, false, false, 10, []));
            muted.Create(new PlanDraft("未来提醒", day.AddDays(1), false, true, 10, []));
            Check(muted.ClaimReminders(day).Count == 0, "disabled and future reminders not claimed");
            var dueEntry = muted.List(day).Last();
            muted.ClaimReminders(day.AddDays(1));
            muted.Change(dueEntry.Id, dueEntry.Revision, "start", "", day.AddDays(1));
            Check(muted.List(day).Last().Status == "running", "background reminder does not invalidate visible action revision");
            var broken = new PlanStore(Path.Combine(root, "broken"));
            Directory.CreateDirectory(Path.GetDirectoryName(broken.DatabasePath)!);
            File.WriteAllText(broken.DatabasePath, "not a database");
            try { broken.List(day); throw new Exception("corrupt database accepted"); }
            catch (Microsoft.Data.Sqlite.SqliteException) { Check(File.ReadAllText(broken.DatabasePath) == "not a database", "corrupt database preserved, never reset silently"); }
            var draft = PlanHub.DraftFromText("明天下午3点半提醒我整理资料", day);
            Check(draft.Start == day.Date.AddDays(1).AddHours(15).AddMinutes(30) && PlanHub.IsPlanRequest(draft.Title), "chat draft parses tomorrow afternoon half hour");
            Check(PlanHub.DraftFromText("每天09:15提醒我喝水", day).Daily, "daily draft inferred but remains unpersisted");
            Check(!PlanHub.IsPlanRequest("读取 D:\\资料\\计划.pdf"), "file reading not intercepted as plan creation");
            ModelTests().GetAwaiter().GetResult();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            store.Create(new PlanDraft("准备明天的会议资料，核对合同与交付时间", DateTime.Today.AddHours(15), false, false, 45, ["核对合同条款，记录需确认的问题", "整理交付时间并保存结果"]));
            Render(new PlanWindow(store), 1000, 720, "plans-wide.png");
            Render(new PlanWindow(store), 760, 560, "plans-small.png");
            Render(new PlanDraftWindow(draft, store), 460, 500, "plan-draft-small.png");
            Console.WriteLine($"PLAN_SMOKE_OK {_count}; no API calls, no foreground windows, isolated temporary database.");
        }
        finally { Directory.Delete(root, true); }
    }
    static void Render(Window window, int width, int height, string filename)
    {
        if (window is PlanWindow plans)
        {
            var refresh = (Task)typeof(PlanWindow).GetMethod("RefreshAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(plans, null)!;
            var frame = new DispatcherFrame();
            refresh.ContinueWith(_ => window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame); refresh.GetAwaiter().GetResult();
            var entries = (ListBox)plans.FindName("Entries");
            Check(entries.Items.Count > 0 && entries.SelectedItem is PlanEntry, "populated plan list " + filename);
        }
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var output = File.Create(Path.Combine(Environment.CurrentDirectory, filename))) encoder.Save(output);
        Check(content.ActualWidth > 0 && content.ActualHeight > 0, "offscreen layout " + filename);
        window.Close();
    }
    static async Task ModelTests()
    {
        var model = new DeepSeekService(new HttpClient(new StepHandler()));
        var steps = await model.SuggestPlanStepsAsync("test-key", "整理文档", CancellationToken.None);
        Check(steps.SequenceEqual(new[] { "列清单", "核对结果" }), "AI suggestion parsed as draft only with simulated API");
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        try { await model.SuggestPlanStepsAsync("test-key", "整理文档", cancel.Token); throw new Exception("not cancelled"); }
        catch (OperationCanceledException) { Check(true, "AI draft cancellation"); }
    }
    sealed class StepHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = "[\"列清单\",\"核对结果\"]" } } } })) });
        }
    }
}
