namespace XiaoQiangPet.Models;

public sealed class PetProfile
{
    public bool OnboardingCompleted { get; set; }
    public string Name { get; set; } = "小强";
    public string OwnerNickname { get; set; } = string.Empty;
    public DateTime? Birthday { get; set; }
    public double Activity { get; set; } = 52;
    public double Attachment { get; set; } = 58;
    public double Curiosity { get; set; } = 48;
    public List<string> Habits { get; set; } = ["爱干净", "工作陪伴"];
    public List<string> Hobbies { get; set; } = ["发呆", "零食"];
    public string CustomHabits { get; set; } = string.Empty;
    public string CustomHobbies { get; set; } = string.Empty;

    public PetProfile Clone() => new()
    {
        OnboardingCompleted = OnboardingCompleted,
        Name = Name,
        OwnerNickname = OwnerNickname,
        Birthday = Birthday,
        Activity = Activity,
        Attachment = Attachment,
        Curiosity = Curiosity,
        Habits = [.. Habits],
        Hobbies = [.. Hobbies],
        CustomHabits = CustomHabits,
        CustomHobbies = CustomHobbies
    };

    public void Normalize()
    {
        Name = CleanSingleLine(Name, "小强", 12);
        OwnerNickname = CleanSingleLine(OwnerNickname, string.Empty, 12);
        Activity = NormalizePercent(Activity, 52);
        Attachment = NormalizePercent(Attachment, 58);
        Curiosity = NormalizePercent(Curiosity, 48);
        Habits = NormalizeTags(Habits, 6);
        Hobbies = NormalizeTags(Hobbies, 6);
        CustomHabits = CleanSingleLine(CustomHabits, string.Empty, 40);
        CustomHobbies = CleanSingleLine(CustomHobbies, string.Empty, 40);
        if (Birthday is { } birthday && (birthday.Year < 2000 || birthday.Date > DateTime.Today)) Birthday = null;
    }

    public string DescribeForChat()
    {
        var temperament = $"活泼度 {Activity:0}/100，黏人度 {Attachment:0}/100，好奇度 {Curiosity:0}/100";
        var habits = string.Join("、", Habits.Concat(SplitCustomTags(CustomHabits)).Distinct());
        var hobbies = string.Join("、", Hobbies.Concat(SplitCustomTags(CustomHobbies)).Distinct());
        return $"名字：{Name}；{temperament}；习惯：{(habits.Length == 0 ? "未设置" : habits)}；爱好：{(hobbies.Length == 0 ? "未设置" : hobbies)}。";
    }

    public bool HasHabit(string habit) => Habits.Contains(habit, StringComparer.Ordinal);
    public bool HasHobby(string hobby) => Hobbies.Contains(hobby, StringComparer.Ordinal);

    private static double NormalizePercent(double value, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 100) : fallback;

    private static string CleanSingleLine(string? value, string fallback, int maxLength)
    {
        var clean = string.Join(" ", (value ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (clean.Length == 0) return fallback;
        return clean.Length <= maxLength ? clean : clean[..maxLength];
    }

    private static List<string> NormalizeTags(IEnumerable<string>? values, int maximum) =>
        (values ?? []).Select(value => CleanSingleLine(value, string.Empty, 12))
            .Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).Take(maximum).ToList();

    private static IEnumerable<string> SplitCustomTags(string value) =>
        value.Split([',', '，', '、', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
