namespace XiaoQiangPet.Services;

public enum HomeCareAction { Feed, Pet, Play, Groom, Stretch, Rest, WatchWindow }
public enum HomeReaction { None, Song, HungryMeow, LonelyMeow }

public sealed class HomeWellbeingSave
{
    public int Hunger { get; set; } = 25;
    public int Happiness { get; set; } = 70;
    public int Sleepiness { get; set; } = 25;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UnixEpoch;
    public DateTimeOffset LastAttentionAt { get; set; } = DateTimeOffset.UnixEpoch;
    public DateTimeOffset? LastSongAt { get; set; }
    public DateTimeOffset? LastMeowAt { get; set; }
    public double HungerFraction { get; set; }
    public double SleepinessFraction { get; set; }
    public double HappinessFraction { get; set; }
}

public sealed partial class StoryGame
{
    private void NormalizeWellbeing()
    {
        Data.Wellbeing ??= new();
        var state = Data.Wellbeing;
        state.Hunger = Math.Clamp(state.Hunger, 0, 100);
        state.Happiness = Math.Clamp(state.Happiness, 0, 100);
        state.Sleepiness = Math.Clamp(state.Sleepiness, 0, 100);
        state.HungerFraction = double.IsFinite(state.HungerFraction) ? Math.Clamp(state.HungerFraction, 0, 0.999) : 0;
        state.SleepinessFraction = double.IsFinite(state.SleepinessFraction) ? Math.Clamp(state.SleepinessFraction, 0, 0.999) : 0;
        state.HappinessFraction = double.IsFinite(state.HappinessFraction) ? Math.Clamp(state.HappinessFraction, 0, 0.999) : 0;
        if (state.UpdatedAt == default || state.UpdatedAt > DateTimeOffset.UtcNow)
            state.UpdatedAt = DateTimeOffset.UnixEpoch;
        if (state.LastAttentionAt == default || state.LastAttentionAt > DateTimeOffset.UtcNow)
            state.LastAttentionAt = DateTimeOffset.UnixEpoch;
    }

    public bool AdvanceWellbeing(DateTimeOffset now)
    {
        var state = Data.Wellbeing;
        if (state.UpdatedAt == DateTimeOffset.UnixEpoch) {
            Change(() => {
                state.UpdatedAt = now;
                if (state.LastAttentionAt == DateTimeOffset.UnixEpoch) state.LastAttentionAt = now;
            });
            return true;
        }
        var minutes = Math.Clamp((now - state.UpdatedAt).TotalMinutes, 0, 12 * 60);
        if (minutes < 5) return false;
        Change(() => {
            var steps = (int)(minutes / 5);
            state.HungerFraction += steps / 3.0;
            state.SleepinessFraction += steps / 4.0;
            state.HappinessFraction += steps / 6.0;
            state.Hunger = Math.Min(100, state.Hunger + (int)state.HungerFraction);
            state.Sleepiness = Math.Min(100, state.Sleepiness + (int)state.SleepinessFraction);
            state.Happiness = Math.Max(0, state.Happiness - (int)state.HappinessFraction);
            state.HungerFraction %= 1;
            state.SleepinessFraction %= 1;
            state.HappinessFraction %= 1;
            state.UpdatedAt = now;
        });
        return true;
    }

    public void CareAtHome(HomeCareAction action, DateTimeOffset now)
    {
        Change(() => {
            var state = Data.Wellbeing;
            state.Hunger = Math.Clamp(state.Hunger + (action switch {
                HomeCareAction.Feed => -24, HomeCareAction.Play => 5, _ => 0
            }), 0, 100);
            state.Happiness = Math.Clamp(state.Happiness + (action switch {
                HomeCareAction.Pet => 9, HomeCareAction.Play => 16,
                HomeCareAction.Groom => 7, HomeCareAction.Stretch => 4,
                HomeCareAction.WatchWindow => 5,
                HomeCareAction.Feed => 3, HomeCareAction.Rest => 3, _ => 0
            }), 0, 100);
            state.Sleepiness = Math.Clamp(state.Sleepiness + (action switch {
                HomeCareAction.Play => 6, HomeCareAction.Stretch => -4,
                HomeCareAction.Rest => -32, _ => 0
            }), 0, 100);
            state.UpdatedAt = now;
            state.LastAttentionAt = now;
        });
    }

    public static HomeReaction ChooseHomeReaction(HomeWellbeingSave state, DateTimeOffset now)
    {
        if (state.UpdatedAt == DateTimeOffset.UnixEpoch) return HomeReaction.None;
        if (state.Hunger >= 80 && (state.LastMeowAt is null || now - state.LastMeowAt >= TimeSpan.FromMinutes(5)))
            return HomeReaction.HungryMeow;
        if (now - state.LastAttentionAt >= TimeSpan.FromMinutes(20) &&
            (state.LastMeowAt is null || now - state.LastMeowAt >= TimeSpan.FromMinutes(8)))
            return HomeReaction.LonelyMeow;
        if (state.Happiness >= 82 && state.Hunger < 70 && state.Sleepiness < 75 &&
            (state.LastSongAt is null || now - state.LastSongAt >= TimeSpan.FromMinutes(12)) &&
            now - state.LastAttentionAt < TimeSpan.FromMinutes(15))
            return HomeReaction.Song;
        return HomeReaction.None;
    }

    public void RecordHomeReaction(HomeReaction reaction, DateTimeOffset now)
    {
        if (reaction == HomeReaction.None) return;
        Change(() => {
            if (reaction == HomeReaction.Song) Data.Wellbeing.LastSongAt = now;
            else Data.Wellbeing.LastMeowAt = now;
        });
    }

    public void RecordHomeAttention(DateTimeOffset now)
    {
        if (now - Data.Wellbeing.LastAttentionAt < TimeSpan.FromMinutes(1)) return;
        Change(() => Data.Wellbeing.LastAttentionAt = now);
    }
}
