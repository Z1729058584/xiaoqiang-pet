using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;

namespace XiaoQiangPet;

public partial class SettingsWindow : Window
{
    private static readonly string[] HabitOptions = ["早起", "夜猫子", "爱干净", "贪吃", "爱午睡", "工作陪伴"];
    private static readonly string[] HobbyOptions = ["音乐", "阅读", "游戏", "编程", "电影", "零食", "发呆"];
    private readonly CredentialService _credentials = new();
    private readonly DeepSeekService _deepSeek = new();
    private readonly SoundService _previewSound;

    public AppSettings ResultSettings { get; }
    public PetProfile ResultProfile { get; }
    public BehaviorPreferences ResultBehavior { get; }

    public SettingsWindow(AppSettings settings, PetProfile profile, BehaviorPreferences behavior)
    {
        InitializeComponent();
        ResultSettings = settings.Clone();
        ResultProfile = profile.Clone();
        ResultBehavior = behavior.Clone();
        BuildOptions(HabitPanel, HabitOptions, ResultProfile.Habits);
        BuildOptions(HobbyPanel, HobbyOptions, ResultProfile.Hobbies);
        SkinListBox.ItemsSource = PetSkinService.All;
        for (var hour = 0; hour < 24; hour++)
        {
            QuietStartBox.Items.Add($"{hour:00}:00");
            QuietEndBox.Items.Add($"{hour:00}:00");
        }
        LoadValues();
        _previewSound = new SoundService(() => true, () => VolumeSlider.Value);
        Closed += (_, _) => _previewSound.Dispose();
    }

    private void LoadValues()
    {
        TitleText.Text = $"{ResultProfile.Name}的设置";
        SoundCheckBox.IsChecked = ResultSettings.SoundEnabled;
        VolumeSlider.Value = ResultSettings.Volume;
        MovementCheckBox.IsChecked = ResultSettings.MovementEnabled;
        TopmostCheckBox.IsChecked = ResultSettings.AlwaysOnTop;
        StartupCheckBox.IsChecked = ResultSettings.StartWithWindows;
        SkinListBox.SelectedItem = PetSkinService.Get(ResultSettings.SkinId);
        AiChatCheckBox.IsChecked = ResultSettings.AiChatEnabled;
        VoiceCheckBox.IsChecked = ResultSettings.VoiceEnabled;
        VoiceSpeakCheckBox.IsChecked = ResultSettings.VoiceSpeakEnabled;
        AliyunSpeechCheckBox.IsChecked = ResultSettings.UseAliyunSpeech;
        AliyunAppKeyBox.Text = ResultSettings.AliyunSpeechAppKey;
        NameBox.Text = ResultProfile.Name;
        OwnerBox.Text = ResultProfile.OwnerNickname;
        BirthdayPicker.SelectedDate = ResultProfile.Birthday;
        ActivitySlider.Value = ResultProfile.Activity;
        AttachmentSlider.Value = ResultProfile.Attachment;
        CuriositySlider.Value = ResultProfile.Curiosity;
        CustomHabitsBox.Text = ResultProfile.CustomHabits;
        CustomHobbiesBox.Text = ResultProfile.CustomHobbies;
        FrequencySlider.Value = ResultBehavior.Frequency;
        FollowCursorCheckBox.IsChecked = ResultBehavior.FollowCursor;
        ReminderCheckBox.IsChecked = ResultBehavior.GentleReminders;
        WelcomeCheckBox.IsChecked = ResultBehavior.WelcomeBack;
        QuietStartBox.SelectedIndex = ResultBehavior.QuietStartHour;
        QuietEndBox.SelectedIndex = ResultBehavior.QuietEndHour;
        try
        {
            ApiKeyBox.Password = _credentials.ReadApiKey() ?? string.Empty;
            ApiStatusText.Text = ApiKeyBox.Password.Length > 0 ? "已安全保存在 Windows 凭据库" : "尚未填写";
            AliyunAccessKeyIdBox.Text = _credentials.ReadAliyunAccessKeyId() ?? string.Empty;
            AliyunAccessKeySecretBox.Password = _credentials.ReadAliyunAccessKeySecret() ?? string.Empty;
            AliyunStatusText.Text = AliyunAccessKeyIdBox.Text.Length > 0 && AliyunAccessKeySecretBox.Password.Length > 0
                ? "阿里云 AK/SK 已保存在 Windows 凭据库；录音会发送到阿里云做语音转文字。"
                : "请填写 RAM 用户的 AccessKey ID / Secret（AppKey 已预填）。";
        }
        catch
        {
            ApiStatusText.Text = "无法读取已保存的密钥";
            AliyunStatusText.Text = "无法读取已保存的阿里云密钥";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageBox.Show("宠物名字不能为空。", "桌宠设置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ResultSettings.SoundEnabled = SoundCheckBox.IsChecked == true;
        ResultSettings.SkinId = (SkinListBox.SelectedItem as PetSkinDefinition)?.Id ?? PetSkinService.DefaultSkinId;
        ResultSettings.Volume = VolumeSlider.Value;
        ResultSettings.MovementEnabled = MovementCheckBox.IsChecked == true;
        ResultSettings.AlwaysOnTop = TopmostCheckBox.IsChecked == true;
        ResultSettings.StartWithWindows = StartupCheckBox.IsChecked == true;
        ResultSettings.AiChatEnabled = AiChatCheckBox.IsChecked == true;
        ResultSettings.VoiceEnabled = VoiceCheckBox.IsChecked == true;
        ResultSettings.VoiceSpeakEnabled = VoiceSpeakCheckBox.IsChecked == true;
        ResultSettings.UseAliyunSpeech = AliyunSpeechCheckBox.IsChecked == true;
        ResultSettings.AliyunSpeechAppKey = AliyunAppKeyBox.Text.Trim();
        ResultProfile.Name = NameBox.Text;
        ResultProfile.OwnerNickname = OwnerBox.Text;
        ResultProfile.Birthday = BirthdayPicker.SelectedDate;
        ResultProfile.Activity = ActivitySlider.Value;
        ResultProfile.Attachment = AttachmentSlider.Value;
        ResultProfile.Curiosity = CuriositySlider.Value;
        ResultProfile.Habits = SelectedTags(HabitPanel);
        ResultProfile.Hobbies = SelectedTags(HobbyPanel);
        ResultProfile.CustomHabits = CustomHabitsBox.Text;
        ResultProfile.CustomHobbies = CustomHobbiesBox.Text;
        ResultBehavior.Frequency = FrequencySlider.Value;
        ResultBehavior.FollowCursor = FollowCursorCheckBox.IsChecked == true;
        ResultBehavior.GentleReminders = ReminderCheckBox.IsChecked == true;
        ResultBehavior.WelcomeBack = WelcomeCheckBox.IsChecked == true;
        ResultBehavior.QuietStartHour = Math.Max(0, QuietStartBox.SelectedIndex);
        ResultBehavior.QuietEndHour = Math.Max(0, QuietEndBox.SelectedIndex);
        ResultProfile.Normalize();
        ResultBehavior.Normalize();
        ResultSettings.Normalize();
        try
        {
            _credentials.SaveApiKey(ApiKeyBox.Password);
            _credentials.SaveAliyunAccessKeyId(AliyunAccessKeyIdBox.Text);
            _credentials.SaveAliyunAccessKeySecret(AliyunAccessKeySecretBox.Password);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"密钥保存失败：{ex.Message}", "桌宠设置", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
    }

    private async void TestApi_Click(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Password.Trim();
        if (key.Length == 0)
        {
            ApiStatusText.Text = "请先填写 API Key";
            return;
        }
        TestApiButton.IsEnabled = false;
        ApiStatusText.Text = "正在连接……";
        try
        {
            await _deepSeek.TestConnectionAsync(key, CancellationToken.None);
            ApiStatusText.Text = "连接成功";
        }
        catch (OperationCanceledException) { ApiStatusText.Text = "连接超时"; }
        catch (Exception ex) { ApiStatusText.Text = ex.Message; }
        finally { TestApiButton.IsEnabled = true; }
    }

    private void TestMeow_Click(object sender, RoutedEventArgs e)
    {
        _previewSound.Play(SoundCue.Meow);
    }

    private void TestPurr_Click(object sender, RoutedEventArgs e) => _previewSound.Play(SoundCue.Purr);

    private void SkinList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SkinListBox.SelectedItem is not PetSkinDefinition skin) return;
        SkinNameText.Text = skin.Name;
        SkinDescriptionText.Text = skin.Description;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri($"pack://application:,,,/{skin.ResourceBasePath}/{skin.PreviewFrame}.png", UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        SkinPreviewImage.Source = image;
    }

    private static void BuildOptions(Panel panel, IEnumerable<string> options, IEnumerable<string> selected)
    {
        foreach (var option in options)
        {
            panel.Children.Add(new CheckBox
            {
                Content = option,
                Tag = option,
                IsChecked = selected.Contains(option),
                Margin = new Thickness(0, 0, 16, 7)
            });
        }
    }

    private static List<string> SelectedTags(Panel panel) => panel.Children.OfType<CheckBox>()
        .Where(box => box.IsChecked == true).Select(box => box.Tag?.ToString() ?? string.Empty)
        .Where(value => value.Length > 0).ToList();

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
