using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class PlanWindow : Window
{
    private readonly PlanStore _store;
    private IReadOnlyList<PlanEntry> _entries = [];
    private bool _busy;
    private int _selectionVersion;
    private string? _noteEntry;
    private readonly Dictionary<string, string> _noteDrafts = new();
    public PlanWindow(PlanStore? store = null)
    {
        InitializeComponent(); _store = store ?? PlanHub.Store;
        Loaded += async (_, _) => await Execute(RefreshAsync);
        PlanHub.Notification += OnNotice;
        Closed += (_, _) => PlanHub.Notification -= OnNotice;
        Status.Text = PlanHub.LastNotice;
    }
    private void OnNotice(string message) => Status.Text = message;
    private async Task Execute(Func<Task> operation)
    {
        if (_busy) return;
        _busy = true; Details.IsEnabled = false; Entries.IsEnabled = ViewTabs.IsEnabled = false;
        try { await operation(); }
        catch (Exception ex) { Status.Text = "未完成：" + ex.Message; }
        finally { _busy = false; Details.IsEnabled = Entries.IsEnabled = ViewTabs.IsEnabled = true; }
    }
    private async Task RefreshAsync()
    {
        var selected = (Entries.SelectedItem as PlanEntry)?.Id;
        _entries = await Task.Run(() => _store.List(DateTime.Now));
        ApplyFilter(selected);
        var today = _entries.Where(e => e.Due.Date == DateTime.Today).ToArray();
        Summary.Text = $"今天已完成 {today.Count(e => e.Status == "done")} / {today.Length} 项 · 进行中 {_entries.Count(e => e.Status == "running")} 项 · 逾期未结束 {_entries.Count(e => e.Due < DateTime.Now && e.Status is not ("done" or "skipped"))} 项";
    }
    private void ApplyFilter(string? selected = null)
    {
        if (Entries is null) return;
        var filtered = _entries.Where(e => ViewTabs.SelectedIndex switch
        {
            1 => e.Due.Date > DateTime.Today && e.Status is not ("done" or "skipped"),
            2 => e.Status is "done" or "skipped",
            _ => e.Due.Date <= DateTime.Today && e.Status is not ("done" or "skipped")
        }).ToArray();
        Entries.ItemsSource = filtered;
        Entries.SelectedItem = filtered.FirstOrDefault(e => e.Id == selected) ?? filtered.FirstOrDefault();
    }
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (ReferenceEquals(e.Source, ViewTabs)) ApplyFilter(); }
    private async void Entry_Changed(object sender, SelectionChangedEventArgs e)
    {
        var version = ++_selectionVersion;
        if (_noteEntry is not null) _noteDrafts[_noteEntry] = Note.Text;
        _noteEntry = null;
        StepsPanel.Children.Clear(); History.Text = ""; Note.Clear();
        if (Entries.SelectedItem is not PlanEntry entry) { DetailTitle.Text = "暂无计划"; DetailTime.Text = ""; return; }
        DetailTitle.Text = entry.Title;
        _noteEntry = entry.Id;
        Note.Text = _noteDrafts.GetValueOrDefault(entry.Id, "");
        DetailTime.Text = $"{entry.Due:yyyy-MM-dd HH:mm} · {entry.StatusLabel} · 预计 {entry.Minutes} 分钟";
        MoveDate.SelectedDate = DateTime.Today.AddDays(1); MoveTime.Text = entry.Due.ToString("HH:mm");
        for (var i = 0; i < entry.Steps.Length; i++)
        {
            var index = i;
            var check = new CheckBox { Content = new TextBlock { Text = entry.Steps[i].Title, TextWrapping = TextWrapping.Wrap }, IsChecked = entry.Steps[i].Done, Margin = new Thickness(0, 5, 0, 5), IsEnabled = entry.Status is not ("done" or "skipped") };
            check.Click += async (_, _) => await Execute(async () =>
            {
                try { await Task.Run(() => _store.Change(entry.Id, entry.Revision, "step", "", DateTime.Now, step: index)); }
                finally { await RefreshAsync(); }
            });
            StepsPanel.Children.Add(check);
        }
        try
        {
            var logs = await Task.Run(() => _store.History(entry.Id));
            if (version == _selectionVersion) History.Text = string.Join("\n\n", logs.Reverse().Select(l => $"{l.At.ToLocalTime():MM-dd HH:mm}  {l.Action}\n{l.Note}"));
        }
        catch (Exception ex) { if (version == _selectionVersion) Status.Text = ex.Message; }
    }
    public async void OpenDraft(string text = "")
    {
        var editor = new PlanDraftWindow(PlanHub.DraftFromText(text, DateTime.Now), _store) { Owner = this };
        if (editor.ShowDialog() == true) await Execute(async () => { await RefreshAsync(); Status.Text = "计划已持久保存。"; });
    }
    private void New_Click(object sender, RoutedEventArgs e) => OpenDraft();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Execute(RefreshAsync);
    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not PlanEntry entry) return;
        var action = (string)((Button)sender).Tag;
        if (action is "complete" or "skip" && MessageBox.Show(this, action == "complete" ? "确认这项计划已经实际完成？" : "跳过本次？历史和后续重复计划将保留。", "确认执行记录", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await Execute(async () =>
        {
            DateTime? due = null;
            if (action == "postpone") due = CombineDate(MoveDate.SelectedDate, MoveTime.Text);
            var note = Note.Text;
            await Task.Run(() => _store.Change(entry.Id, entry.Revision, action, note, DateTime.Now, due));
            Note.Clear(); _noteDrafts.Remove(entry.Id);
            await RefreshAsync(); Status.Text = "执行记录已保存。";
        });
    }
    internal static DateTime CombineDate(DateTime? date, string time)
    {
        if (date is null || !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock)) throw new InvalidOperationException("请选择日期，时间格式为 HH:mm。");
        return date.Value.Date + clock.ToTimeSpan();
    }
    private async void Archive_Click(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not PlanEntry entry || MessageBox.Show(this, "停止此计划今后的每日重复？现有未完成项仍保留。", "停止重复", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await Execute(async () => { await Task.Run(() => _store.Archive(entry.PlanId, DateTime.Now)); await RefreshAsync(); Status.Text = "已停止生成后续每日记录。"; });
    }
    private async void Backup_Click(object sender, RoutedEventArgs e) => await SaveCopy(true);
    private async void Export_Click(object sender, RoutedEventArgs e) => await SaveCopy(false);
    private async Task SaveCopy(bool backup)
    {
        var picker = new SaveFileDialog { Filter = backup ? "SQLite 备份|*.db" : "JSON 导出|*.json", FileName = "plans-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), OverwritePrompt = true };
        if (picker.ShowDialog(this) != true) return;
        await Execute(async () => { await Task.Run(() => { if (backup) _store.Backup(picker.FileName); else _store.Export(picker.FileName, DateTime.Now); }); Status.Text = "已保存：" + picker.FileName; });
    }
}
