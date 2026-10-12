using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class BehaviorScheduler
{
    private readonly Random _random;
    private readonly Dictionary<BehaviorAction, DateTime> _cooldowns = new();

    public BehaviorScheduler(Random random) => _random = random;

    public TimeSpan NextDecisionDelay(PetProfile profile, BehaviorPreferences preferences)
    {
        var activityFactor = (profile.Activity + preferences.Frequency) / 200;
        var seconds = 18 - activityFactor * 11 + _random.NextDouble() * 5;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 22));
    }

    public BehaviorAction Choose(
        DateTime now,
        PetProfile profile,
        BehaviorPreferences preferences,
        PetSnapshot pet,
        bool movementEnabled)
    {
        if (preferences.IsQuietTime(now))
        {
            return pet.Energy < 96 && IsAvailable(BehaviorAction.Sleep, now)
                ? Select(BehaviorAction.Sleep, now)
                : BehaviorAction.Idle;
        }

        var engagementChance = 0.08 + preferences.Frequency / 100 * 0.92;
        if (_random.NextDouble() > engagementChance) return BehaviorAction.Idle;

        if (pet.Energy < 18 && IsAvailable(BehaviorAction.Sleep, now)) return Select(BehaviorAction.Sleep, now);

        var choices = new List<(BehaviorAction Action, double Weight)>
        {
            (BehaviorAction.Idle, 18),
            (BehaviorAction.Groom, 7 + (profile.HasHabit("爱干净") ? 14 : 0)),
            (BehaviorAction.Stretch, 9 + (profile.HasHabit("爱午睡") ? 4 : 0)),
            (BehaviorAction.SeekAttention, preferences.GentleReminders ? 5 + profile.Attachment * 0.18 : 0),
            (BehaviorAction.Play, 4 + profile.Activity * 0.16 + (profile.HasHobby("游戏") ? 10 : 0)),
            (BehaviorAction.ObserveCursor, 4 + profile.Curiosity * 0.16),
            (BehaviorAction.Greet, preferences.GentleReminders ? 4 + profile.Attachment * 0.05 : 0)
        };
        if (profile.HasHobby("音乐")) choices.Add((BehaviorAction.Sing, 7 + profile.Activity * 0.05));
        if (movementEnabled) choices.Add((BehaviorAction.Walk, 8 + profile.Activity * 0.22));
        if (pet.Hunger > 75 && preferences.GentleReminders) choices.Add((BehaviorAction.SeekAttention, 16));
        if (pet.Energy < 35) choices.Add((BehaviorAction.Sleep, 18));
        if (profile.HasHabit("夜猫子") && now.Hour >= 20) choices.Add((BehaviorAction.Play, 12));
        if (profile.HasHabit("早起") && now.Hour is >= 6 and < 10) choices.Add((BehaviorAction.Walk, 12));
        if (profile.HasHabit("工作陪伴") && now.Hour is >= 9 and < 18) choices.Add((BehaviorAction.ObserveCursor, 10));
        if (!preferences.FollowCursor) choices.RemoveAll(choice => choice.Action == BehaviorAction.ObserveCursor);
        if (!movementEnabled) choices.RemoveAll(choice => choice.Action == BehaviorAction.Walk);

        var available = choices.Where(choice => choice.Weight > 0 && IsAvailable(choice.Action, now)).ToList();
        if (available.Count == 0) return BehaviorAction.Idle;
        var total = available.Sum(choice => choice.Weight);
        var roll = _random.NextDouble() * total;
        foreach (var choice in available)
        {
            roll -= choice.Weight;
            if (roll <= 0) return Select(choice.Action, now);
        }
        return Select(available[^1].Action, now);
    }

    private bool IsAvailable(BehaviorAction action, DateTime now) =>
        !_cooldowns.TryGetValue(action, out var until) || now >= until;

    private BehaviorAction Select(BehaviorAction action, DateTime now)
    {
        var seconds = action switch
        {
            BehaviorAction.SeekAttention => 38,
            BehaviorAction.Greet => 75,
            BehaviorAction.Play => 28,
            BehaviorAction.ObserveCursor => 22,
            BehaviorAction.Groom => 24,
            BehaviorAction.Stretch => 30,
            BehaviorAction.Sleep => 50,
            BehaviorAction.Walk => 10,
            BehaviorAction.Sing => 180,
            _ => 3
        };
        _cooldowns[action] = now.AddSeconds(seconds);
        return action;
    }
}
