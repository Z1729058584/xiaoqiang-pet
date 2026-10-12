using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class DocumentTaskWindow : Window
{
    private readonly CredentialService _credentials;
    private readonly DocumentTaskService _tasks = new();
    private readonly DeepSeekService _model = new();
    private DocumentBatch? _batch;
    private string[]? _selectedFiles;
    private CancellationTokenSource? _cancel;
    private bool _exiting;
    private readonly bool _standalone;

    public DocumentTaskWindow(CredentialService credentials, bool standalone = false)
    {
        InitializeComponent();
        _credentials = credentials;
        _standalone = standalone;
        RefreshHistory();
    }

    private string? ChooseDirectory(string title)
    {
        var picker = new OpenFolderDialog { Title = title, Multiselect = false };
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }

    private void Source_Click(object sender, RoutedEventArgs e)
    {
        var folder = ChooseDirectory("授权读取的资料目录");
        if (folder is null) return;
        SourceBox.Text = folder;
        _selectedFiles = null;
        InvalidateBatch();
    }
    private void Files_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Multiselect = true, Filter = "支持的资料|*.txt;*.md;*.doc;*.docx;*.xlsx;*.pdf|所有文件|*.*" };
        if (picker.ShowDialog(this) != true) return;
        _selectedFiles = picker.FileNames;
        SourceBox.Text = string.Join("；", _selectedFiles);
        InvalidateBatch();
    }
    private void Output_Click(object sender, RoutedEventArgs e)
    {
        var folder = ChooseDirectory("报告输出目录");
        if (folder is not null) OutputBox.Text = folder;
    }
    private void Scope_Changed(object sender, RoutedEventArgs e) { if (IsInitialized) InvalidateBatch(); }
    private void InvalidateBatch() { _batch = null; FilesList.ItemsSource = null; ConsentBox.IsChecked = false; }

    private void Busy(bool value)
    {
        ScanButton.IsEnabled = RunButton.IsEnabled = FileButton.IsEnabled = SourceButton.IsEnabled = OutputButton.IsEnabled = RecursiveBox.IsEnabled = !value;
        ConsentBox.IsEnabled = !value;
        RetrySaveButton.IsEnabled = !value && HistoryList.SelectedItem is DocumentTaskRecord r && r.Draft.Length > 0 && r.ReportPath.Length == 0;
        CancelButton.IsEnabled = value;
    }

    private IProgress<string> TaskProgress()
    {
        var operation = _cancel;
        return new Progress<string>(s => { if (operation is not null && ReferenceEquals(_cancel, operation)) TaskStatus.Text = s; });
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_cancel is not null) return;
        InvalidateBatch();
        _cancel = new CancellationTokenSource();
        Busy(true);
        try
        {
            _batch = _selectedFiles is not null
                ? await DocumentTaskService.ScanFilesAsync(_selectedFiles, TaskProgress(), _cancel.Token)
                : await DocumentTaskService.ScanAsync(SourceBox.Text, RecursiveBox.IsChecked == true, TaskProgress(), _cancel.Token);
            FilesList.ItemsSource = _batch.Sources.Select(s => $"[{s.Id}] {s.Path} · {s.Text.Length} 字符");
            NoticesBox.Text = string.Join(Environment.NewLine, _batch.Sources.Select(s => $"读取成功：{s.Path}").Concat(_batch.Notices));
            TaskStatus.Text = $"已读取 {_batch.Sources.Count} 个文件，{_batch.Notices.Count} 条范围/失败提示；尚未发送至模型。";
        }
        catch (OperationCanceledException) { TaskStatus.Text = "扫描已取消"; }
        catch (Exception ex) { TaskStatus.Text = ex.Message; }
        finally { _cancel.Dispose(); _cancel = null; Busy(false); }
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_cancel is not null) return;
        if (_batch is null || _batch.Sources.Count == 0) { TaskStatus.Text = "请先扫描有效资料。"; return; }
        if (ConsentBox.IsChecked != true) { TaskStatus.Text = "请先确认正文上传授权。"; return; }
        if (string.IsNullOrWhiteSpace(GoalBox.Text)) { TaskStatus.Text = "请填写任务目标。"; return; }
        try
        {
            DocumentTaskService.ValidateDirectory(OutputBox.Text);
            var key = _credentials.ReadApiKey();
            if (string.IsNullOrWhiteSpace(key)) { TaskStatus.Text = "请先在桌宠设置中配置 DeepSeek API Key。"; return; }
            var batch = _batch;
            var goal = GoalBox.Text.Trim();
            var output = OutputBox.Text;
            _cancel = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            Busy(true);
            var record = await _tasks.RunAsync(batch, goal, output, true,
                (b, g, t) => _model.AnalyzeDocumentsAsync(key, b, g, t, TaskProgress()),
                TaskProgress(), _cancel.Token);
            TaskStatus.Text = record.State + (record.Error.Length > 0 ? "：" + record.Error : "") +
                (record.ReportPath.Length > 0 ? " · " + record.ReportPath : "");
            RefreshHistory(record.Id);
            ConsentBox.IsChecked = false;
        }
        catch (Exception ex) { TaskStatus.Text = ex.Message; }
        finally { _cancel?.Dispose(); _cancel = null; Busy(false); }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) { _cancel?.Cancel(); CancelButton.IsEnabled = false; }
    private void RefreshHistory(string? selected = null)
    {
        try
        {
            var records = _tasks.LoadRecent();
            HistoryList.ItemsSource = records;
            HistoryList.SelectedItem = records.FirstOrDefault(r => r.Id == selected) ?? records.FirstOrDefault();
        }
        catch (Exception ex) { TaskStatus.Text = "任务记录读取失败：" + ex.Message; }
    }
    private void History_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is DocumentTaskRecord r)
        {
            ResultBox.Text = $"{r.State}\n{r.ReportPath}\n{r.Error}\n\n{r.Draft}";
            RetrySaveButton.IsEnabled = _cancel is null && r.Draft.Length > 0 && r.ReportPath.Length == 0;
            RevealButton.IsEnabled = File.Exists(r.ReportPath);
        }
        else { RetrySaveButton.IsEnabled = false; RevealButton.IsEnabled = false; }
    }
    private async void RetrySave_Click(object sender, RoutedEventArgs e)
    {
        if (_cancel is not null || HistoryList.SelectedItem is not DocumentTaskRecord record) return;
        var output = ChooseDirectory("重新授权报告输出目录");
        if (output is null) return;
        _cancel = new CancellationTokenSource();
        Busy(true);
        try { await _tasks.RetrySaveAsync(record, output, _cancel.Token); TaskStatus.Text = "保存已完成"; RefreshHistory(record.Id); }
        catch (Exception ex) { TaskStatus.Text = "保存未完成：" + ex.Message; }
        finally { _cancel.Dispose(); _cancel = null; Busy(false); }
    }
    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not DocumentTaskRecord record || !File.Exists(record.ReportPath)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{record.ReportPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { TaskStatus.Text = ex.Message; }
    }
    public void CloseForExit() { _exiting = true; _cancel?.Cancel(); Close(); }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_exiting || _standalone) { _cancel?.Cancel(); return; }
        e.Cancel = true;
        Hide();
    }
}
