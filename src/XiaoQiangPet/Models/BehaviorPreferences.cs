namespace XiaoQiangPet.Models;

public sealed class BehaviorPreferences
{
    public double Frequency { get; set; } = 52;
    public int QuietStartHour { get; set; } = 23;
    public int QuietEndHour { get; set; } = 8;
    public bool FollowCursor { get; set; } = true;
    public bool GentleReminders { get; set; } = true;
    public bool WelcomeBack { get; set; } = true;

    public BehaviorPreferences Clone() => new()
    {
        Frequency = Frequency,
        QuietStartHour = QuietStartHour,
        QuietEndHour = QuietEndHour,
        FollowCursor = FollowCursor,
        GentleReminders = GentleReminders,
        WelcomeBack = WelcomeBack
    };

    public void Normalize()
    {
        Frequency = double.IsFinite(Frequency) ? Math.Clamp(Frequency, 0, 100) : 52;
        QuietStartHour = Math.Clamp(QuietStartHour, 0, 23);
        QuietEndHour = Math.Clamp(QuietEndHour, 0, 23);
    }

    public bool IsQuietTime(DateTime time) => QuietStartHour == QuietEndHour
        ? false
        : QuietStartHour < QuietEndHour
            ? time.Hour >= QuietStartHour && time.Hour < QuietEndHour
            : time.Hour >= QuietStartHour || time.Hour < QuietEndHour;
}
