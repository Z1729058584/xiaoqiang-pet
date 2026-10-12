namespace XiaoQiangPet.Models;

public sealed class PetSnapshot
{
    public double Hunger { get; set; } = 18;
    public double Energy { get; set; } = 82;
    public double Mood { get; set; } = 76;
    public double Bond { get; set; } = 12;
    public int InteractionCount { get; set; }
    public int CompanionDays { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastSeenAt { get; set; } = DateTime.Now;
    public DateTime? LastCompanionDate { get; set; }
    public double? Left { get; set; }
    public double? Top { get; set; }

    public void Normalize()
    {
        Hunger = double.IsFinite(Hunger) ? Math.Clamp(Hunger, 0, 100) : 18;
        Energy = double.IsFinite(Energy) ? Math.Clamp(Energy, 0, 100) : 82;
        Mood = double.IsFinite(Mood) ? Math.Clamp(Mood, 0, 100) : 76;
        Bond = double.IsFinite(Bond) ? Math.Clamp(Bond, 0, 100) : 12;
        InteractionCount = Math.Max(0, InteractionCount);
        CompanionDays = Math.Max(1, CompanionDays);
        if (CreatedAt.Year < 2020 || CreatedAt > DateTime.Now.AddDays(1)) CreatedAt = DateTime.Now;
        if (LastSeenAt.Year < 2020 || LastSeenAt > DateTime.Now.AddDays(1)) LastSeenAt = DateTime.Now;
        if (Left is not null && !double.IsFinite(Left.Value)) Left = null;
        if (Top is not null && !double.IsFinite(Top.Value)) Top = null;
    }
}
