namespace XiaoQiangPet.Services;

public enum ShopItem { Towel, Snack, Drawing }
public enum ShopResponse { Encourage, Wait }
public sealed class ShopSave
{
    public bool Started { get; set; }
    public bool Paused { get; set; }
    public int Step { get; set; }
    public ShopItem? Item { get; set; }
    public ShopResponse?[] Responses { get; set; } = [null, null, null];
    public int Pending { get; set; } = -1;
    public int Favorite { get; set; }
    public VisitWelcome? PreviousWelcome { get; set; }
    public bool HasMap { get; set; }
    public bool? Helped { get; set; }
}

public sealed partial class StoryGame
{
    public const string ShopTitle = "小强带你去串门";
    public const string ShopGift = "街角小店的掌印相框";
    public static readonly string[] ShopItemNames = ["熟悉的小毛巾", "分享的小零食", "一张问候画"];
    public static readonly string[] ShopSpots = ["门边风铃", "柜台纸袋", "窗边画本"];
    public bool ShopUnfinished => Data.Shop is { Started: true, Step: < 4 };
    public bool ShopActive => ShopUnfinished && !Data.Shop.Paused;
    private bool OtherAdventure => Data.Destination != null || Data.FollowUp.Started && Data.FollowUp.Step < 3 || BellActive || VisitActive;
    public bool CanStartShop => !Data.Shop.Started && !OtherAdventure;
    public bool CanResumeShop => ShopUnfinished && !OtherAdventure;
    public int SuggestedShopSpot => Enumerable.Range(0, 3).Select(i => (Data.Shop.Favorite + i) % 3)
        .FirstOrDefault(i => Data.Shop.Responses[i] == null, -1);

    private void NormalizeV07()
    {
        Data.Shop ??= new();
        var s = Data.Shop;
        if (s.Responses is not { Length: 3 }) s.Responses = [null, null, null];
        for (var i = 0; i < 3; i++) if (s.Responses[i] is { } response && !Enum.IsDefined(response)) s.Responses[i] = null;
        if (s.Item is { } item && !Enum.IsDefined(item)) s.Item = null;
        if (s.PreviousWelcome is { } welcome && !Enum.IsDefined(welcome)) s.PreviousWelcome = null;
        s.Favorite = Math.Clamp(s.Favorite, 0, 2);
        // An interrupted approach is replayed after restart; never invent an observation.
        s.Pending = -1;
        if (Data.Memories.Any(m => m.Gift == ShopGift)) { s.Started = true; s.Step = 4; s.Paused = false; return; }
        if (!s.Started) { Data.Shop = new(); return; }
        s.Step = Math.Clamp(s.Step, 0, 3);
        if (s.Item == null) s.Step = 0;
        else if (s.Step >= 2 && s.Responses.Any(r => r == null)) s.Step = 1;
        else if (s.Step == 3 && s.Helped == null) s.Step = 2;
        if (OtherAdventure) s.Paused = true;
    }
    public void StartShop()
    {
        if (!CanStartShop) return;
        Change(() => {
            Data.Shop = new() { Started = true, HasMap = Data.Visit.Step == 4,
                PreviousWelcome = Data.Visit.Step == 4 ? Data.Visit.Welcome : null,
                Favorite = Data.Habits.Counts.Max() >= 3 ? Array.IndexOf(Data.Habits.Counts, Data.Habits.Counts.Max()) switch { 0 => 0, 1 => 1, _ => 2 } : 0 };
            ClearInvitation();
        });
    }
    public void PauseShop()
    {
        if (ShopActive) Change(() => { Data.Shop.Paused = true; Data.Shop.Pending = -1; });
    }
    public void ResumeShop()
    {
        if (CanResumeShop) Change(() => { Data.Shop.Paused = false; ClearInvitation(); });
    }
    public void SelectShopItem(ShopItem item)
    {
        if (ShopActive && Data.Shop.Step == 0 && Enum.IsDefined(item)) Change(() => Data.Shop.Item = item);
    }
    public bool EnterShop()
    {
        if (!ShopActive || Data.Shop.Step != 0 || Data.Shop.Item == null) return false;
        Change(() => Data.Shop.Step = 1); return true;
    }
    public bool BeginShopSpot(int spot)
    {
        if (!ShopActive || Data.Shop.Step != 1 || spot is < 0 or > 2 || Data.Shop.Pending >= 0 || Data.Shop.Responses[spot] != null) return false;
        Change(() => Data.Shop.Pending = spot); return true;
    }
    public bool RespondShop(int spot, ShopResponse response, double attendedSeconds)
    {
        if (!ShopActive || Data.Shop.Step != 1 || spot is < 0 or > 2 || Data.Shop.Pending != spot ||
            Data.Shop.Responses[spot] != null || !Enum.IsDefined(response) || !double.IsFinite(attendedSeconds) || attendedSeconds < 2.4) return false;
        Change(() => {
            Data.Shop.Responses[spot] = response; Data.Shop.Pending = -1;
            if (Data.Shop.Responses.All(r => r != null)) Data.Shop.Step = 2;
        }); return true;
    }
    public bool ChooseShopEnding(bool help)
    {
        if (!ShopActive || Data.Shop.Step != 2 || Data.Shop.Responses.Any(r => r == null)) return false;
        Change(() => { Data.Shop.Helped = help; Data.Shop.Step = 3; }); return true;
    }
    public bool FinishShop(DateTimeOffset now)
    {
        if (!ShopActive || Data.Shop.Step != 3 || Data.Shop.Helped == null || Data.Shop.Responses.Any(r => r == null)) return false;
        Change(() => {
            if (!Data.Memories.Any(m => m.Gift == ShopGift)) {
                Data.Memories.Add(new(ShopTitle, ShopEnding, ShopGift, now)); Data.Bond += 3;
                var slot = Array.FindIndex(Data.Placements, string.IsNullOrEmpty);
                if (slot >= 0) Data.Placements[slot] = ShopGift;
            }
            Data.DisplayGift = ShopGift; Data.Shop.Step = 4; Data.Shop.Paused = false;
        }); return true;
    }
    public string ShopGreeting => (Data.Shop.HasMap ? "出门前，小强又看了看朋友画的小窝地图。今天换我们去认门。" : "街角鱼店的老板招招手：带小强来坐坐吧，今天不赶时间。") +
        (Data.Shop.PreviousWelcome == VisitWelcome.Space ? "孩子记得上次的约定，坐在门边等它准备好。" : Data.Shop.PreviousWelcome == VisitWelcome.Together ? "孩子认出了你们，蹲下来陪它看门口的风铃。" : "孩子把画本放低，让新朋友先看看自己。") +
        (Data.Shop.Item is { } item ? "你带着" + ShopItemNames[(int)item] + "，小强回头确认你还在。" : "");
    public string ShopSpotText(int spot) => spot switch {
        0 => "风铃忽然响了一声，小强停住脚步，耳朵朝声音转过去。" + (Data.Shop.Item == ShopItem.Towel ? "你把熟悉的毛巾放在身旁，它闻了闻，慢慢放松下来。" : "它看向你，等一个安心的回应。"),
        1 => "柜台边的空纸袋沙沙作响。小强想伸爪，又先看了看老板。" + (Data.Shop.Item == ShopItem.Snack ? "你把带来的零食分给小伙伴，老板也点头让它看看纸袋。" : "老板把空纸袋放平：里面没有东西，可以看。"),
        _ => "孩子翻开画本，留出一个空白角落。小强凑过去，又怕碰花还没干的颜色。" + (Data.Shop.Item == ShopItem.Drawing ? "你递上带来的问候画，孩子把它夹进画本，空白的一页留给今天。" : "孩子挪开颜料，让它放心靠近。")
    };
    public string ShopEnding => (Data.Shop.Helped == true
        ? "今天的小帮手：你和小强陪老板整理好了门口的纸袋。孩子画下它认真守在旁边的样子，把画装进小相框。"
        : "今天的好朋友：你们没有急着帮忙，而是陪孩子看完画本。小强靠在窗边，老板把这段安静午后画进小相框。") +
        (Data.Shop.Responses.Count(r => r == ShopResponse.Wait) >= 2 ? "你给它足够的时间，它最后主动走近了朋友。" : "每次犹豫时，你都在旁边轻声鼓励，它记住了这份陪伴。") +
        "回家后，掌印相框有了自己的位置。下次经过街角，我们还可以打声招呼。";
}
