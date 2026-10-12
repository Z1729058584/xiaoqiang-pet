namespace XiaoQiangPet.Services;

public enum RainChoice { Care, Letter, Company }
public enum MemoryContext { Homecoming, Window, Bell, Visit }
public sealed class RainStorySave
{
    public bool Started { get; set; }
    public int Step { get; set; }
    public RainChoice? Choice { get; set; }
    public int SceneVersion { get; set; }
    public int Wipes { get; set; }
    public int LetterStage { get; set; }
    public bool SatTogether { get; set; }
    public bool InteractionsDone => Wipes >= 3 && LetterStage >= 2 && SatTogether;
}
public sealed class SharedMemorySave
{
    public Dictionary<MemoryContext, DateTimeOffset> Spoken { get; set; } = [];
    public DateTimeOffset? NextAt { get; set; }
}
public sealed record RainPage(string Title, string Text);

public sealed partial class StoryGame
{
    public const string RainTitle = "你给我留的灯";
    public static readonly string[] RainGifts = ["叠好的小毛巾", "晾干的纸条", "雨夜书签"];
    public static readonly string[] RainChoiceNames = ["先帮它擦干", "一起看纸条", "陪它在窗边坐坐"];
    public bool RainCompleted => Data.Rain.Step == 3;
    public bool CanStartRain => !Data.Rain.Started && Data.Chapters[0] >= 1 && !IsAway && !BellActive && !VisitActive;
    private void NormalizeV05()
    {
        Data.Rain ??= new(); Data.SharedMemory ??= new(); Data.SharedMemory.Spoken ??= [];
        var rain = Data.Rain;
        if (rain.Choice is { } choice && !Enum.IsDefined(choice)) rain.Choice = null;
        var earned = Data.Memories.FirstOrDefault(m => m.Title == RainTitle && RainGifts.Contains(m.Gift));
        if (earned != null) { rain.Started = true; rain.Step = 3; rain.Choice = (RainChoice)Array.IndexOf(RainGifts, earned.Gift); }
        else { rain.Step = rain.Started ? Math.Clamp(rain.Step, 0, 2) : 0; if (rain.Step == 2 && rain.Choice == null) rain.Step = 1; }
        rain.Wipes = Math.Clamp(rain.Wipes, 0, 3);
        rain.LetterStage = Math.Clamp(rain.LetterStage, 0, 2);
        if (rain.SceneVersion >= 1 && rain.Step == 2 && !rain.InteractionsDone) rain.Step = 1;
        foreach (var key in Data.SharedMemory.Spoken.Keys.Where(k => !Enum.IsDefined(k)).ToArray()) Data.SharedMemory.Spoken.Remove(key);
        if (Data.Invitations.LastOffered is { } kind && !Enum.IsDefined(kind)) Data.Invitations.LastOffered = null;
        if (IsAway && BellUnfinished) Data.BellSearch.Paused = true;
    }
    public void StartRain()
    {
        if (CanStartRain) Change(() => { Data.Rain = new() { Started = true }; ClearInvitation(); });
    }
    public static RainPage RainPageAt(int step, RainChoice? choice) => step switch {
        0 => new("一 · 门外的雨声", "傍晚下起了雨。小强从鱼店回来，耳朵尖挂着水珠，嘴里叼着一张湿纸条。它在门口停了停，看见屋里的灯还亮着，才轻轻叫了一声。\n\n你把门打开，它没有立刻放下纸条，而是先蹭了蹭你的脚边。"),
        1 => new("二 · 先做哪件小事", "纸条上的字晕开了一角。桌上有一条干毛巾，窗边的位置也空着。小强望着你，尾巴慢慢绕到脚边。\n\n这一刻，没有急着要完成的事。"),
        2 when choice == RainChoice.Care => new("三 · 毛巾里的温度", "你先用毛巾擦干它的耳朵，再轻轻包住背上的湿毛。小强起初站得笔直，后来把下巴放到了你的手边。\n\n等它暖和起来，你们才打开纸条：老板说，雨大就别急着来，家里总有人等你。"),
        2 when choice == RainChoice.Letter => new("三 · 纸上的小掌印", "你们把纸条铺在桌上。小强用爪子压住一角，你慢慢辨认：雨大就别急着来。背面还有一行小字：周末，带孩子去认认你家的门。\n\n原来老板一直记着那个约定。你先替小强擦干，再把纸条夹好，等一个晴天。"),
        2 => new("三 · 不必说话的晚上", "你擦掉它身上的雨水，抱着它在窗边坐下。雨点一颗颗滑过玻璃，小强也不催着你看纸条。\n\n过了很久，你们才一起读完老板的留言。你从书里找出一张书签，记下今天的日期：有些陪伴，不需要说什么。"),
        _ => new("尾声 · 灯还亮着", RainEnding(choice ?? RainChoice.Care))
    };
    public static string RainEnding(RainChoice choice) => choice switch {
        RainChoice.Care => "那晚，你先替小强擦干了湿毛。它记住了毛巾里的温度，后来从鱼店回来，总想先靠近你一会儿。叠好的小毛巾留在家里，等着下一个需要温暖的晚上。",
        RainChoice.Letter => "你们一起读出了纸条背面的约定：老板打算带孩子来认门。晾干的纸条留了下来。每次想起鱼店，小强都会惦记，这个家也会迎来新朋友。",
        _ => "那晚，你们在窗边安静坐了很久。雨夜书签记下了这段不用说话的陪伴。后来再坐到窗边，小强偶尔回头看看你，像在问：今天也一起吗？"
    };
    public bool AdvanceRain(int expectedStep, RainChoice? choice, DateTimeOffset now)
    {
        var rain = Data.Rain;
        if (!rain.Started || rain.Step != expectedStep || rain.Step >= 3 || IsAway || BellActive || VisitActive) return false;
        if (rain.Step == 1 && (choice == null || !Enum.IsDefined(choice.Value))) return false;
        if (rain.SceneVersion >= 1 && (rain.Step == 1 || rain.Step == 2 && !rain.InteractionsDone)) return false;
        Change(() => {
            if (rain.Step == 1) rain.Choice = choice;
            if (rain.Step == 2) {
                var selected = rain.Choice!.Value;
                var gift = RainGifts[(int)selected];
                Data.Memories.Add(new(RainTitle, RainEnding(selected), gift, now));
                Data.Bond += 3;
                var slot = Array.FindIndex(Data.Placements, string.IsNullOrEmpty);
                if (slot >= 0) Data.Placements[slot] = gift;
                Data.DisplayGift = gift;
            }
            rain.Step++;
        });
        return true;
    }
    public void PrepareRainScene()
    {
        if (!Data.Rain.Started || Data.Rain.SceneVersion >= 1) return;
        Change(() => {
            var rain = Data.Rain;
            rain.SceneVersion = 1;
            // Older step 2 already narrated all activities. Preserve that progress and ending.
            if (rain.Step >= 2) { rain.Wipes = 3; rain.LetterStage = 2; rain.SatTogether = true; }
        });
    }
    public static bool ApplyRainInteraction(RainStorySave rain, RainChoice action)
    {
        if (rain.Step != 1 || !Enum.IsDefined(action)) return false;
        if (action == RainChoice.Care && rain.Wipes >= 3 || action == RainChoice.Letter && rain.LetterStage >= 2 || action == RainChoice.Company && rain.SatTogether) return false;
        rain.Choice ??= action;
        if (action == RainChoice.Care) rain.Wipes++;
        else if (action == RainChoice.Letter) rain.LetterStage++;
        else rain.SatTogether = true;
        if (rain.InteractionsDone) rain.Step = 2;
        return true;
    }
    public bool RecordRainInteraction(RainChoice action)
    {
        var rain = Data.Rain;
        if (!rain.Started || rain.SceneVersion != 1 || rain.Step != 1 || IsAway || BellActive || VisitActive || !Enum.IsDefined(action)) return false;
        if (action == RainChoice.Care && rain.Wipes >= 3 || action == RainChoice.Letter && rain.LetterStage >= 2 || action == RainChoice.Company && rain.SatTogether) return false;
        Change(() => ApplyRainInteraction(Data.Rain, action));
        return true;
    }
    public string SharedMemoryLine(MemoryContext context)
    {
        if (context == MemoryContext.Visit && Data.Visit.Step == 4) return "朋友画的地图还在。下次来，他们会沿着那条小路找到我。";
        if (context == MemoryContext.Bell && Data.BellSearch.Completed && Array.IndexOf(Data.Placements, Gifts[9]) is var slot && slot >= 0)
            return $"铃铛现在挂在{new[] { "窗边", "展示台", "窝边" }[slot]}。上次我们一起把它找回来，这回可要放稳。";
        if (!RainCompleted) return "";
        return (context, Data.Rain.Choice) switch {
            (MemoryContext.Homecoming, RainChoice.Care) => "我回来了。还记得那晚的毛巾吗？今天也想先靠着你一会儿。",
            (MemoryContext.Homecoming, RainChoice.Letter) => "我回来了。老板纸条上写的那个约定，我还记得。等朋友来时，要把这里收拾好。",
            (MemoryContext.Window, RainChoice.Company) => "这里还是那晚的位置。今天没有那场雨，也想和你安静坐一会儿。",
            _ => ""
        };
    }
    public string RecallSharedMemory(MemoryContext context, DateTimeOffset now)
    {
        var line = SharedMemoryLine(context);
        if (line.Length == 0 || IsAway || BellActive || Data.SharedMemory.NextAt > now ||
            Data.SharedMemory.Spoken.TryGetValue(context, out var last) && now - last < TimeSpan.FromHours(24)) return "";
        Change(() => { Data.SharedMemory.Spoken[context] = now; Data.SharedMemory.NextAt = now.AddMinutes(8); });
        return line;
    }
}
