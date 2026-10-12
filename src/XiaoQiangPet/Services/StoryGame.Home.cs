namespace XiaoQiangPet.Services;

public enum HomeHabit { Window, Bedtime, Memories }

public sealed class HomeHabitSave
{
    public int[] Counts { get; set; } = [0, 0, 0];
    public DateTimeOffset?[] LastRecorded { get; set; } = [null, null, null];
    public bool Enabled { get; set; } = true;
}

public sealed class FollowUpSave
{
    public bool Started { get; set; }
    public int Step { get; set; }
    public bool? Waited { get; set; }
    public bool? LeftNote { get; set; }
    public bool? Invited { get; set; }
}

public sealed record FollowUpPage(string Title, string Text, string A, string B);

public sealed partial class StoryGame
{
    public bool IsAway => Data.Destination != null || Data.FollowUp.Started && Data.FollowUp.Step < 3 || ShopActive;
    public bool CanStartFollowUp => Data.Chapters[0] == 3 && !Data.FollowUp.Started && !IsAway && !BellActive && !VisitActive && Data.Care > 0;
    public static readonly string[] HabitNames = ["一起看窗外", "睡前摸摸头", "一起看收藏"];

    private void NormalizeV03()
    {
        Data.Habits ??= new();
        if (Data.Habits.Counts is not { Length: 3 }) Data.Habits.Counts = [0, 0, 0];
        if (Data.Habits.LastRecorded is not { Length: 3 }) Data.Habits.LastRecorded = [null, null, null];
        for (var i = 0; i < 3; i++) Data.Habits.Counts[i] = Math.Clamp(Data.Habits.Counts[i], 0, 12);
        Data.FollowUp ??= new();
        Data.FollowUp.Step = Math.Clamp(Data.FollowUp.Step, 0, 3);
        if (Data.Memories.Any(m => m.Gift == Gifts[9])) { Data.FollowUp.Started = true; Data.FollowUp.Step = 3; }
        if (!Data.FollowUp.Started) Data.FollowUp.Step = 0;
        // A legacy timed trip wins if a hand-edited save contains two adventures.
        if (Data.Destination != null && Data.FollowUp.Step < 3) Data.FollowUp.Started = false;
    }

    public bool RecordHabit(HomeHabit habit, double attendedSeconds, DateTimeOffset now)
    {
        var i = (int)habit;
        if (i < 0 || i >= 3 || IsAway || !Data.Habits.Enabled || !double.IsFinite(attendedSeconds) || attendedSeconds < 6 || Data.Habits.Counts[i] >= 12) return false;
        if (Data.Habits.LastRecorded[i] is { } last && now - last < TimeSpan.FromMinutes(2)) return false;
        Change(() => { Data.Habits.Counts[i]++; Data.Habits.LastRecorded[i] = now; });
        return true;
    }

    public void SetLearning(bool enabled) => Change(() => Data.Habits.Enabled = enabled);
    public void ResetHabits() => Change(() => Data.Habits = new() { Enabled = Data.Habits.Enabled });
    public string HabitDescription(int i) => Data.Habits.Counts[i] switch {
        < 3 => "还在慢慢熟悉",
        < 7 => "开始期待这件小事",
        _ => "已经成了共同的习惯"
    };

    public void StartFollowUp()
    {
        if (!CanStartFollowUp) return;
        Change(() => { Data.Care--; Data.FollowUp = new() { Started = true }; });
    }

    public FollowUpPage FollowUpPage
    {
        get {
            var f = Data.FollowUp;
            var old = Data.Choices.TryGetValue(Gifts[0], out var helped)
                ? helped ? "它想起第一次替老板找小票，记得门缝里容易卡住纸片。今天那里果然有一张纸条。" : "老板曾给这位试吃员留过小碟子。今天碟子倒扣着，下面压着一张纸条。"
                : "它沿着熟悉的门口找了找，在门边发现了一张纸条。";
            return f.Step switch {
                0 => new("一 · 今天的门没有开", "往常这个时候，鱼店已经有了清水和冰块的声音。今天门却关着。" + old + "\n\n纸条上写着：去接放学的孙女，晚点回来。原来老板也有自己的约定。", "在门边等一会儿", "去问问屋顶邻居"),
                1 => new("二 · 留一点心意", (f.Waited == true ? "小强在门边等了一会儿，听见街角传来孩子的笑声。" : "邻居告诉它，今天是孩子第一次参加学校演出，老板去接她一起回家。") + "\n\n老板没有忘记它，只是今天多了一件重要的事。小强想在门边留一点东西。", "留一张爪印纸条", "留下带来的小零食"),
                2 => new("三 · 你也有一个家", (f.LeftNote == true ? "老板回来时，先看见纸上那个歪歪的爪印。他把纸条认真收进围裙口袋。" : "老板看见门口的小零食，笑着说：原来今天轮到你招待我了。") + "\n\n他送给小强一枚小铃铛：挂在家里吧，回去时轻轻响一下，就有人知道你回来了。", "邀请老板下次来坐坐", "安静陪他走到街口"),
                _ => new("尾声 · 归家铃铛", Data.Memories.FirstOrDefault(m => m.Gift == Gifts[9])?.Text ?? "故事已结束，小强记得这一天。", "", "")
            };
        }
    }

    public void ChooseFollowUp(int expectedStep, bool first, DateTimeOffset now)
    {
        var f = Data.FollowUp;
        if (!f.Started || f.Step >= 3 || f.Step != expectedStep || Data.Destination != null) return;
        Change(() => {
            if (f.Step == 0) f.Waited = first;
            if (f.Step == 1) f.LeftNote = first;
            if (f.Step == 2) {
                f.Invited = first;
                var ending = first
                    ? "老板答应下次带孙女来认认门。小强把铃铛挂在窝边，转头看你：原来家也可以装下新朋友。"
                    : "它没有催老板开店，只陪他走到街口。回家时铃铛轻轻响了。今天它明白，每个人都有想回去的地方。";
                if (!Data.Memories.Any(m => m.Gift == Gifts[9])) {
                    Data.Memories.Add(new("老板没来开门的那天", ending, Gifts[9], now));
                    Data.Bond += 3;
                    Data.DisplayGift = Gifts[9];
                    var slot = Array.FindIndex(Data.Placements, string.IsNullOrEmpty);
                    if (slot >= 0) Data.Placements[slot] = Gifts[9];
                }
            }
            f.Step++;
        });
    }
}
