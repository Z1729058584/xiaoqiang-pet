namespace XiaoQiangPet.Services;

public enum VisitPrep { Box, Fish, Keepsake }
public enum VisitWelcome { Together, Space }
public sealed class VisitSave
{
    public bool Started { get; set; }
    public bool Paused { get; set; }
    public int Step { get; set; }
    public List<VisitPrep> Preparations { get; set; } = [];
    public VisitWelcome? Welcome { get; set; }
    public bool[] Observed { get; set; } = [false, false, false];
    public int[] Stickers { get; set; } = [-1, -1, -1];
    public int BellSlot { get; set; } = -1;
    public RainChoice? RainChoice { get; set; }
    public int Favorite { get; set; } = -1;
}

public sealed partial class StoryGame
{
    public const string VisitTitle = "朋友来做客";
    public const string VisitGiftName = "朋友画的小窝地图";
    public static readonly string[] PrepNames = ["整理纸箱", "准备小鱼", "摆出纪念物"];
    public static readonly string[] TourNames = ["窗边", "纸箱", "小窝"];
    public bool VisitUnfinished => Data.Visit.Started && Data.Visit.Step < 4;
    public bool VisitActive => VisitUnfinished && !Data.Visit.Paused;
    public bool CanStartVisit => !Data.Visit.Started && !IsAway && !BellActive;
    private void NormalizeV06()
    {
        Data.Visit ??= new();
        var v = Data.Visit;
        v.Preparations = (v.Preparations ?? []).Where(p => Enum.IsDefined(p)).Distinct().Take(2).ToList();
        if (v.Observed is not { Length: 3 }) v.Observed = [false, false, false];
        if (v.Stickers is not { Length: 3 }) v.Stickers = [-1, -1, -1];
        var used = new HashSet<int>();
        for (var i = 0; i < 3; i++) if (v.Stickers[i] is < 0 or > 2 || !v.Observed[v.Stickers[i]] || !used.Add(v.Stickers[i])) v.Stickers[i] = -1;
        if (v.Welcome is { } welcome && !Enum.IsDefined(welcome)) v.Welcome = null;
        if (v.RainChoice is { } rain && !Enum.IsDefined(rain)) v.RainChoice = null;
        v.BellSlot = Math.Clamp(v.BellSlot, -1, 2); v.Favorite = Math.Clamp(v.Favorite, -1, 2);
        v.Step = Math.Clamp(v.Step, 0, 3);
        if (Data.Memories.Any(m => m.Gift == VisitGiftName)) { v.Started = true; v.Step = 4; }
        else if (!v.Started) { Data.Visit = new(); return; }
        else if (v.Preparations.Count != 2) v.Step = 0;
        else if (v.Step >= 2 && v.Welcome == null) v.Step = 1;
        else if (v.Step == 3 && !v.Observed.All(x => x)) v.Step = 2;
        if (IsAway || BellActive) v.Paused = true;
    }
    public void StartVisit()
    {
        if (!CanStartVisit) return;
        Change(() => {
            Data.Visit = new() { Started = true,
                BellSlot = BellUnfinished ? -1 : Array.IndexOf(Data.Placements, Gifts[9]),
                RainChoice = RainCompleted ? Data.Rain.Choice : null,
                Favorite = Data.Habits.Counts.Max() >= 3 ? Array.IndexOf(Data.Habits.Counts, Data.Habits.Counts.Max()) : -1 };
            ClearInvitation();
        });
    }
    public void PauseVisit()
    {
        if (VisitActive) Change(() => Data.Visit.Paused = true);
    }
    public void ResumeVisit()
    {
        if (VisitUnfinished && !IsAway && !BellActive) Change(() => { Data.Visit.Paused = false; ClearInvitation(); });
    }
    public void TogglePreparation(VisitPrep preparation)
    {
        var v = Data.Visit;
        if (!VisitActive || v.Step != 0 || !Enum.IsDefined(preparation)) return;
        if (!v.Preparations.Contains(preparation) && v.Preparations.Count == 2) return;
        Change(() => { if (!v.Preparations.Remove(preparation)) v.Preparations.Add(preparation); });
    }
    public bool InviteGuests()
    {
        if (!VisitActive || Data.Visit.Step != 0 || Data.Visit.Preparations.Count != 2) return false;
        Change(() => Data.Visit.Step = 1); return true;
    }
    public bool WelcomeGuests(VisitWelcome welcome)
    {
        if (!VisitActive || Data.Visit.Step != 1 || !Enum.IsDefined(welcome)) return false;
        Change(() => { Data.Visit.Welcome = welcome; Data.Visit.Step = 2; }); return true;
    }
    public string ObserveVisit(int location)
    {
        if (!VisitActive || Data.Visit.Step != 2 || location is < 0 or > 2) return "";
        if (!Data.Visit.Observed[location]) Change(() => Data.Visit.Observed[location] = true);
        return TourDescription(location);
    }
    public bool BeginVisitMap()
    {
        if (!VisitActive || Data.Visit.Step != 2 || !Data.Visit.Observed.All(x => x)) return false;
        Change(() => Data.Visit.Step = 3); return true;
    }
    public bool PlaceVisitSticker(int sticker, int slot)
    {
        var v = Data.Visit;
        if (!VisitActive || v.Step != 3 || sticker is < 0 or > 2 || slot is < 0 or > 2 || !v.Observed[sticker]) return false;
        if (v.Stickers[slot] == sticker) return false;
        Change(() => { for (var i = 0; i < 3; i++) if (v.Stickers[i] == sticker) v.Stickers[i] = -1; v.Stickers[slot] = sticker; });
        return true;
    }
    public bool ClearVisitSticker(int slot)
    {
        if (!VisitActive || Data.Visit.Step != 3 || slot is < 0 or > 2 || Data.Visit.Stickers[slot] < 0) return false;
        Change(() => Data.Visit.Stickers[slot] = -1); return true;
    }
    public bool CanFinishVisit => VisitActive && Data.Visit.Step == 3 && Data.Visit.Observed.All(x => x) &&
        Data.Visit.Stickers.All(i => i is >= 0 and <= 2) && Data.Visit.Stickers.Distinct().Count() == 3;
    public bool FinishVisit(DateTimeOffset now)
    {
        if (!CanFinishVisit) return false;
        Change(() => {
            var text = VisitEnding;
            Data.Visit.Step = 4; Data.Visit.Paused = false;
            if (!Data.Memories.Any(m => m.Gift == VisitGiftName)) {
                Data.Memories.Add(new(VisitTitle, text, VisitGiftName, now)); Data.Bond += 3;
                var slot = Array.FindIndex(Data.Placements, string.IsNullOrEmpty);
                if (slot >= 0) Data.Placements[slot] = VisitGiftName;
            }
            Data.DisplayGift = VisitGiftName;
        });
        return true;
    }
    public string VisitIntroduction => Data.Visit.RainChoice == RainChoice.Letter
        ? "纸条上的约定终于成真。老板带孙女来认门，孩子抱着画本，想画一张只有朋友才懂的小窝地图。"
        : "鱼店老板带孙女来串门。孩子抱着画本，好奇地问：小强最喜欢家里的哪个角落？今天，就让它当一次小向导。";
    public string VisitGreeting => (Data.Visit.Welcome == VisitWelcome.Together
        ? "你蹲在小强旁边，陪它迎接朋友。孩子先伸出手背，让它自己决定靠近多少。"
        : "你给小强留出一条安静的路。孩子没有追过去，而是坐下来等它自己走近。") +
        (Data.Visit.Favorite == 0 ? "它先望向熟悉的窗边，像是已经选好了第一站。" : Data.Visit.Favorite == 1 ? "它靠在你身旁，熟悉的陪伴让它慢慢放松。" : Data.Visit.Favorite == 2 ? "它回头看了看收藏，想把自己的小故事介绍给朋友。" : "它歪着头打量画本，过了一会儿，才向前迈了一小步。");
    public string TourDescription(int location) => location switch {
        0 => "孩子在窗边画了一束光：原来这里能看见小强每天等过的风。" + (Data.Visit.BellSlot == 0 ? "她发现窗边的铃铛，又画了一个金色小圆点。" : ""),
        1 => Data.Visit.Preparations.Contains(VisitPrep.Box) ? "整理好的纸箱空出一个角落。孩子给它画上小门：这是小强的秘密基地。" : "纸箱边还留着玩过的折痕。孩子没有抹掉它们：住过的地方才会有这些痕迹。",
        _ => "到了小窝边，大家都放轻了声音。孩子画了一颗安静的星星。" + (Data.Visit.RainChoice == RainChoice.Care ? "你拿出那条小毛巾，小强把下巴靠上去。" : Data.Visit.RainChoice == RainChoice.Company ? "你们说起那个一起看雨的晚上。" : "")
    };
    public string VisitEnding => "你们一起完成了小窝地图。" +
        (Data.Visit.Preparations.Contains(VisitPrep.Fish) ? "老板尝了准备的小鱼，笑着说今天轮到自己做客了。" : "老板和你慢慢喝完了一杯水。") +
        (Data.Visit.Preparations.Contains(VisitPrep.Keepsake) ? "孩子听完纪念物的来历，在地图旁画了两颗小爱心。" : "孩子在纸角留下一个小掌印。") +
        (Data.Visit.Welcome == VisitWelcome.Space ? "临走时，她记下：先等朋友准备好，再走近。" : "临走时，她记下：有你陪着，陌生的门也会慢慢变熟悉。") +
        "地图从左到右是：" + string.Join("、", Data.Visit.Stickers.Select(i => i is >= 0 and <= 2 ? TourNames[i] : "未贴")) + "。下次来，就沿着这张地图找你。";
}
