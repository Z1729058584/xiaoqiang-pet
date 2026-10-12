using System.Windows;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class PlanDraftWindow : Window
{
    private readonly PlanStore _store;
    private CancellationTokenSource? _generation;
    private bool _closed, _saving;
    public PlanDraftWindow(PlanDraft draft, PlanStore store)
    {
        InitializeComponent(); _store = store;
        TitleBox.Text = draft.Title; DateBox.SelectedDate = draft.Start.Date; TimeBox.Text = draft.Start.ToString("HH:mm");
        MinutesBox.Text = draft.Minutes.ToString(); DailyBox.IsChecked = draft.Daily; ReminderBox.IsChecked = draft.Remind;
        StepsBox.Text = string.Join(Environment.NewLine, draft.Steps);
        Closing += (_, e) => { if (_saving) { e.Cancel = true; return; } _closed = true; _generation?.Cancel(); };
    }
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _generation is not null) return;
        try
        {
            if (!int.TryParse(MinutesBox.Text, out var minutes)) throw new InvalidOperationException("预计时长应为整数分钟。");
            var draft = new PlanDraft(TitleBox.Text.Trim(), PlanWindow.CombineDate(DateBox.SelectedDate, TimeBox.Text), DailyBox.IsChecked == true,
                ReminderBox.IsChecked == true, minutes, StepsBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            PlanStore.Validate(draft);
            _saving = true; SaveButton.IsEnabled = false; SuggestButton.IsEnabled = false;
            await Task.Run(() => _store.Create(draft));
            _saving = false; DialogResult = true;
        }
        catch (Exception ex) { Status.Text = "未保存：" + ex.Message; }
        finally { _saving = false; SaveButton.IsEnabled = true; SuggestButton.IsEnabled = true; }
    }
    private async void Suggest_Click(object sender, RoutedEventArgs e)
    {
        if (_generation is not null || _saving) return;
        if (ConsentBox.IsChecked != true) { Status.Text = "请先确认发送授权；也可以直接手动填写步骤。"; return; }
        if (string.IsNullOrWhiteSpace(TitleBox.Text)) { Status.Text = "请先填写计划名称。"; return; }
        try
        {
            var key = new CredentialService().ReadApiKey();
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("请先在桌宠设置中配置 API Key；本地计划无需 API。");
            _generation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            SaveButton.IsEnabled = SuggestButton.IsEnabled = false; CancelAiButton.IsEnabled = true;
            var title = TitleBox.Text;
            var originalSteps = StepsBox.Text;
            Status.Text = "正在生成步骤草稿，尚未保存或执行…";
            var steps = await new DeepSeekService().SuggestPlanStepsAsync(key, title, _generation.Token);
            if (_closed) return;
            if (TitleBox.Text != title || StepsBox.Text != originalSteps) { Status.Text = "内容已修改，本次建议未覆盖你的编辑。"; return; }
            StepsBox.Text = string.Join(Environment.NewLine, steps);
            Status.Text = "步骤建议已生成，请核对后确认保存。";
        }
        catch (OperationCanceledException) { if (!_closed) Status.Text = "生成已停止或超时，草稿保留。"; }
        catch (Exception ex) { if (!_closed) Status.Text = "生成失败：" + ex.Message; }
        finally { _generation?.Dispose(); _generation = null; SaveButton.IsEnabled = SuggestButton.IsEnabled = true; CancelAiButton.IsEnabled = false; }
    }
    private void CancelAi_Click(object sender, RoutedEventArgs e) => _generation?.Cancel();
}
