using System.Windows;
using System.Windows.Controls;
using XiaoQiangPet.Models;

namespace XiaoQiangPet;

public partial class OnboardingWindow : Window
{
    private static readonly string[] HabitOptions = ["早起", "夜猫子", "爱干净", "贪吃", "爱午睡", "工作陪伴"];
    private static readonly string[] HobbyOptions = ["音乐", "阅读", "游戏", "编程", "电影", "零食", "发呆"];

    public PetProfile ResultProfile { get; }
    public BehaviorPreferences ResultBehavior { get; }

    public OnboardingWindow(PetProfile profile, BehaviorPreferences behavior)
    {
        InitializeComponent();
        ResultProfile = profile.Clone();
        ResultBehavior = behavior.Clone();
        BuildOptions(HabitPanel, HabitOptions, ResultProfile.Habits);
        BuildOptions(HobbyPanel, HobbyOptions, ResultProfile.Hobbies);
        for (var hour = 0; hour < 24; hour++)
        {
            var text = $"{hour:00}:00";
            QuietStartBox.Items.Add(text);
            QuietEndBox.Items.Add(text);
        }
        LoadValues();
        StepTabs.SelectionChanged += (_, _) => UpdateNavigation();
    }

    private void LoadValues()
    {
        NameBox.Text = ResultProfile.Name;
        OwnerBox.Text = ResultProfile.OwnerNickname;
        BirthdayPicker.SelectedDate = ResultProfile.Birthday;
        ActivitySlider.Value = ResultProfile.Activity;
        AttachmentSlider.Value = ResultProfile.Attachment;
        CuriositySlider.Value = ResultProfile.Curiosity;
        CustomHabitsBox.Text = ResultProfile.CustomHabits;
        CustomHobbiesBox.Text = ResultProfile.CustomHobbies;
        FrequencySlider.Value = ResultBehavior.Frequency;
        QuietStartBox.SelectedIndex = ResultBehavior.QuietStartHour;
        QuietEndBox.SelectedIndex = ResultBehavior.QuietEndHour;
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
                Margin = new Thickness(0, 0, 18, 8)
            });
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        StepTabs.SelectedIndex = Math.Max(0, StepTabs.SelectedIndex - 1);
        UpdateNavigation();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (StepTabs.SelectedIndex < StepTabs.Items.Count - 1)
        {
            StepTabs.SelectedIndex++;
            UpdateNavigation();
            return;
        }
        Finish();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        ResultProfile.OnboardingCompleted = true;
        DialogResult = true;
    }

    private void Finish()
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            StepTabs.SelectedIndex = 0;
            NameBox.Focus();
            MessageBox.Show("请给桌面伙伴取一个名字。", "创建桌面伙伴", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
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
        ResultProfile.OnboardingCompleted = true;
        ResultBehavior.Frequency = FrequencySlider.Value;
        ResultBehavior.QuietStartHour = Math.Max(0, QuietStartBox.SelectedIndex);
        ResultBehavior.QuietEndHour = Math.Max(0, QuietEndBox.SelectedIndex);
        ResultProfile.Normalize();
        ResultBehavior.Normalize();
        DialogResult = true;
    }

    private static List<string> SelectedTags(Panel panel) => panel.Children.OfType<CheckBox>()
        .Where(box => box.IsChecked == true).Select(box => box.Tag?.ToString() ?? string.Empty)
        .Where(value => value.Length > 0).ToList();

    private void UpdateNavigation()
    {
        PreviousButton.IsEnabled = StepTabs.SelectedIndex > 0;
        NextButton.Content = StepTabs.SelectedIndex == StepTabs.Items.Count - 1 ? "完成" : "下一步";
    }
}
