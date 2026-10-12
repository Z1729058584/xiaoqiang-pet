using System.Windows;
using XiaoQiangPet.Models;

namespace XiaoQiangPet;

public partial class PetProfileWindow : Window
{
    public PetProfileWindow(PetProfile profile, PetSnapshot pet)
    {
        InitializeComponent();
        NameText.Text = profile.Name;
        PersonalityText.Text = $"活泼 {profile.Activity:0} · 黏人 {profile.Attachment:0} · 好奇 {profile.Curiosity:0}";
        MoodText.Text = $"心情  {pet.Mood:0}";
        MoodBar.Value = pet.Mood;
        HungerText.Text = $"饥饿  {pet.Hunger:0}";
        HungerBar.Value = pet.Hunger;
        EnergyText.Text = $"精力  {pet.Energy:0}";
        EnergyBar.Value = pet.Energy;
        BondText.Text = $"亲密度  {pet.Bond:0}";
        BondBar.Value = pet.Bond;
        HabitsText.Text = $"习惯：{Describe(profile.Habits, profile.CustomHabits)}";
        HobbiesText.Text = $"爱好：{Describe(profile.Hobbies, profile.CustomHobbies)}";
        CompanionText.Text = $"陪伴 {pet.CompanionDays} 天 · 互动 {pet.InteractionCount} 次";
    }

    private static string Describe(IEnumerable<string> values, string custom)
    {
        var all = values.Concat(custom.Split([',', '，', '、'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct();
        var text = string.Join("、", all);
        return text.Length == 0 ? "未设置" : text;
    }
}
