namespace XiaoQiangPet.Services;

public enum SearchSpot { Window, Box, Sofa }
public enum InvitationKind { Window, Keepsake, Bedtime, Bell }
public enum RoomLight { Automatic, Day, Night }
public sealed class BellSearchSave
{
    public bool Started { get; set; }
    public bool Paused { get; set; }
    public bool[] Checked { get; set; } = [false, false, false];
    public bool Revealed { get; set; }
    public bool Found { get; set; }
    public bool Completed { get; set; }
    public int? HungAt { get; set; }
}
public sealed class InvitationSave
{
    public bool Enabled { get; set; } = true;
    public InvitationKind? Pending { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? NextAt { get; set; }
    public int Sequence { get; set; }
    public bool BellSuggested { get; set; }
    public InvitationKind? LastOffered { get; set; }
}
public sealed class RoomSave
{
    public bool PaperOnFloor { get; set; }
    public RoomLight Light { get; set; }
}

public sealed partial class StoryGame
{
    public const string BellMemoryTitle = "铃铛去哪了";
    public bool BellUnfinished => Data.BellSearch.Started && !Data.BellSearch.Completed;
    public bool BellActive => BellUnfinished && !Data.BellSearch.Paused;
    public void PauseBellSearch()
    {
        if (BellActive) Change(() => Data.BellSearch.Paused = true);
    }
    public void ResumeBellSearch()
    {
        if (BellUnfinished && Data.BellSearch.Paused && !IsAway && !VisitActive) Change(() => { Data.BellSearch.Paused = false; ClearInvitation(); });
    }
    public bool CanStartBell => !Data.BellSearch.Started && !IsAway && !VisitActive && Data.Memories.Any(m => m.Gift == Gifts[9]);
    public static readonly string[] SearchSpotNames = ["窗台", "纸箱", "沙发边"];
    private void NormalizeV04()
    {
        Data.BellSearch ??= new(); Data.Invitations ??= new(); Data.Room ??= new();
        var bell = Data.BellSearch;
        if (bell.Checked is not { Length: 3 }) bell.Checked = [false, false, false];
        if (Data.Memories.Any(m => m.Title == BellMemoryTitle)) bell.Started = bell.Completed = bell.Found = true;
        if (!Data.Memories.Any(m => m.Gift == Gifts[9])) Data.BellSearch = new();
        else if (!bell.Started) Data.BellSearch = new();
        else {
            if (bell.Completed) bell.Found = true;
            if (bell.Found) { bell.Revealed = true; bell.Checked = [true, true, true]; }
            bell.Revealed = bell.Checked.All(x => x);
            if (bell.HungAt is < 0 or > 2) bell.HungAt = null;
        }
        if (!Enum.IsDefined(Data.Room.Light)) Data.Room.Light = RoomLight.Automatic;
        var invites = Data.Invitations;
        if (invites.Pending is { } kind && !Enum.IsDefined(kind) || invites.ExpiresAt == null) invites.Pending = null;
        invites.Sequence = Math.Clamp(invites.Sequence, 0, 1_000_000);
    }
    public void StartBellSearch()
    {
        if (!CanStartBell) return;
        Change(() => { Data.BellSearch = new() { Started = true }; ClearInvitation(); });
    }
    public string InspectBell(SearchSpot spot)
    {
        if (!Enum.IsDefined(spot) || !BellActive || IsAway || Data.BellSearch.Found) return "";
        var bell = Data.BellSearch;
        Change(() => {
            bell.Checked[(int)spot] = true;
            if (bell.Checked.All(x => x)) bell.Revealed = true;
        });
        return spot switch {
            _ when bell.Revealed => "线索连起来了。小强顺着红绳低头看向沙发脚边：金色的铃铛就在那儿，可以拾起来了。",
            SearchSpot.Window => "窗台上是一片干叶子，没有铃铛。小强看了看窗扣：窗没开过，它应该还在屋里。",
            SearchSpot.Box => "纸箱里找到一小截红绳。绳子被沙发脚勾过，铃铛大概沿着地板滚走了。",
            _ => "沙发下有一道窄缝，看不清里面。先找找别处的线索，确认铃铛往哪里滚了。"
        };
    }
    public string BellHint => Data.BellSearch.Found ? "找回来了。给它选个不容易滚落的位置吧。"
        : Data.BellSearch.Revealed ? "沙发脚边有一点金色，我们一起把它拾起来。"
        : !Data.BellSearch.Checked[0] ? "窗边有些细碎的东西，但风好像没有吹进来。"
        : !Data.BellSearch.Checked[1] ? "纸箱边留着一点熟悉的红色，闻起来像铃铛上的绳子。"
        : "红绳有一处勾痕。去看看沙发脚边，那里有一道窄缝。";
    public void PickUpBell()
    {
        if (!BellActive || IsAway || !Data.BellSearch.Revealed || Data.BellSearch.Found) return;
        Change(() => Data.BellSearch.Found = true);
    }
    public void FinishBellSearch(int slot, DateTimeOffset now)
    {
        if (!BellActive || IsAway || !Data.BellSearch.Found || slot < 0 || slot > 2) return;
        Change(() => {
            Data.BellSearch.Completed = true; Data.BellSearch.HungAt = slot;
            for (var i = 0; i < 3; i++) if (Data.Placements[i] == Gifts[9]) Data.Placements[i] = "";
            Data.Placements[slot] = Gifts[9];
            Data.Memories.Add(new(BellMemoryTitle, $"你们顺着红绳的痕迹，在沙发脚边找回了铃铛。最后把它挂在{new[] { "窗边", "展示台", "窝边" }[slot]}。小强轻轻碰了碰它，再回头看看你：一个人找不到的东西，两个人就能找到。", Gifts[9], now));
            Data.Bond += 3;
            ClearInvitation();
        });
    }
    public void SetPaper(bool present) { if (Data.Room.PaperOnFloor != present) Change(() => Data.Room.PaperOnFloor = present); }
    public void SetLight(RoomLight light) { if (Enum.IsDefined(light) && Data.Room.Light != light) Change(() => Data.Room.Light = light); }
    public void EnableInvitations(bool enabled)
    {
        Change(() => { Data.Invitations.Enabled = enabled; if (!enabled) ClearInvitation(); });
    }
    private void ClearInvitation() { Data.Invitations.Pending = null; Data.Invitations.ExpiresAt = null; }
    public bool OfferInvitation(DateTimeOffset now, bool canPresent)
    {
        var inv = Data.Invitations;
        if (!canPresent || !inv.Enabled || IsAway || BellActive || VisitActive || inv.Pending != null || inv.NextAt > now) return false;
        var choices = new List<InvitationKind>();
        for (var i = 0; i < 3; i++) {
            if (i == 1 && Data.Memories.Count == 0) continue;
            var habitIndex = i == 1 ? 2 : i == 2 ? 1 : 0;
            if (Data.Habits.LastRecorded[habitIndex] is { } recent && now - recent < TimeSpan.FromMinutes(10)) continue;
            choices.AddRange(Enumerable.Repeat((InvitationKind)i, 1 + Data.Habits.Counts[habitIndex] / 3));
        }
        if (choices.Count == 0) return false;
        if (RainCompleted && Data.Rain.Choice == RainChoice.Company && choices.Contains(InvitationKind.Window)) choices.Add(InvitationKind.Window);
        var kind = CanStartBell && !inv.BellSuggested ? InvitationKind.Bell : choices[inv.Sequence % choices.Count];
        if (kind == inv.LastOffered) kind = choices.FirstOrDefault(k => k != inv.LastOffered, kind);
        Change(() => {
            inv.LastOffered = kind;
            inv.Pending = kind; inv.ExpiresAt = now.AddSeconds(25); inv.NextAt = now.AddMinutes(3);
            inv.Sequence = (inv.Sequence + 1) % 1_000_000;
            if (kind == InvitationKind.Bell) inv.BellSuggested = true;
        });
        return true;
    }
    public void DismissInvitation(DateTimeOffset now)
    {
        if (Data.Invitations.Pending == null) return;
        Change(() => { ClearInvitation(); Data.Invitations.NextAt = now.AddMinutes(3); });
    }
    public InvitationKind? AcceptInvitation(DateTimeOffset now)
    {
        var inv = Data.Invitations;
        if (inv.Pending is not { } kind || inv.ExpiresAt <= now || !inv.Enabled || IsAway || BellActive || VisitActive) return null;
        if (kind == InvitationKind.Bell && !CanStartBell) return null;
        Change(() => {
            ClearInvitation(); inv.NextAt = now.AddMinutes(3);
            if (kind == InvitationKind.Bell) Data.BellSearch = new() { Started = true };
        });
        return kind;
    }
}
