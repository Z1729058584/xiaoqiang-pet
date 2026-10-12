using System.IO;
using System.Text.Json;

namespace XiaoQiangPet.Services;

public sealed record StoryEpisode(string Place, string Title, string Body, string A, string B, string EndA, string EndB, string Gift);
public sealed record StoryMemory(string Title, string Text, string Gift, DateTimeOffset Date);
public sealed class StorySave
{
    public int Version { get; set; } = 7;
    public string CustomGameTitle { get; set; } = "";
    public ShopSave Shop { get; set; } = new();
    public VisitSave Visit { get; set; } = new();
    public RainStorySave Rain { get; set; } = new();
    public SharedMemorySave SharedMemory { get; set; } = new();
    public BellSearchSave BellSearch { get; set; } = new();
    public InvitationSave Invitations { get; set; } = new();
    public RoomSave Room { get; set; } = new();
    public HomeHabitSave Habits { get; set; } = new();
    public HomeWellbeingSave Wellbeing { get; set; } = new();
    public FollowUpSave FollowUp { get; set; } = new();
    public Dictionary<string, bool> Choices { get; set; } = [];
    public string[] Placements { get; set; } = ["", "", ""];
    public double Volume { get; set; } = 0.35;
    public bool Muted { get; set; }
    public int Bond { get; set; }
    public int Care { get; set; }
    public int[] Chapters { get; set; } = [0, 0, 0];
    public int? Destination { get; set; }
    public DateTimeOffset? ReturnAt { get; set; }
    public List<StoryMemory> Memories { get; set; } = [];
    public string DisplayGift { get; set; } = "";
}

public sealed partial class StoryGame
{
    public static string InstanceSuffix => Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") is { Length: > 0 } root
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant())))[..16]
        : "";
    private readonly string _path;
    public DateTimeOffset? LastSavedAt { get; private set; }
    public string UpgradeBackupPath => _path + ".pre-v07.bak";
    public bool CanRestoreUpgradeBackup => File.Exists(UpgradeBackupPath) && !IsAway && !BellActive && !VisitActive;
    public StorySave Data { get; private set; }
    public static readonly string[] Places = ["巷口鱼店", "风吹过的屋顶", "街角小花园"];
    public static readonly string[] Gifts = ["鱼店小票", "蓝色纽扣", "掌印围裙", "风筝碎片", "星星明信片", "屋顶合照", "四叶草", "种子信封", "花园钥匙", "归家铃铛"];
    public static readonly StoryEpisode[] Episodes = [
        new(Places[0], "不是偷吃，是试吃", "纸箱上的鱼店标记，把小强带到了巷口。老板正为一张吹进门缝的小票发愁。柜台上还有一小碟鱼。小强看了看鱼，又看了看门缝。", "先帮忙找小票", "先礼貌地问能否试吃", "它把小票推回老板脚边。老板给它留了鱼，它却先把小票叼回家：这是今天的工作证明。", "得到允许后，它只吃了一口。临走还替老板取回了小票：试吃员也要帮忙。", Gifts[0]),
        new(Places[0], "围裙少了一颗纽扣", "老板换上旧围裙，一颗蓝色纽扣滚到了小强面前。老板笑着说，旧围裙装着这条街许多年的早晨。", "帮老板找针线", "坐下来听旧故事", "小强守着针线盒直到围裙缝好。老板送它一颗备用纽扣，说它是认真工作的伙伴。", "它听完第一天开店的故事，把老板送的备用纽扣藏好。回家后，它把纽扣放在你常坐的位置。", Gifts[1]),
        new(Places[0], "今天有一位小帮手", "老板在门上挂了一块小牌子：欢迎小帮手。小强站得笔直，假装没有看见。午后的客人却都认识它了。", "帮忙迎接客人", "陪老板安静收店", "它认真巡视每个进门的纸袋。老板送来印着小掌印的围裙：不用每天来，有空就好。", "它陪老板等最后一位客人离开。掌印围裙是谢礼，小强把它铺进窝里，像把一个下午带回家。", Gifts[2]),
        new(Places[1], "风里有一封信", "鱼店老板指了指楼梯。屋顶上，一小片风筝挂在晾衣绳边，背面写着：希望今天有人陪我看云。", "留下一枚爪印", "在旁边坐一会儿", "小强用沾水的爪子留了印记。住在楼上的邻居发现后，送它一片备用风筝纸。", "它一直坐到云变成一条鱼。邻居笑着送它风筝纸：谢谢你替我留住这片云。", Gifts[3]),
        new(Places[1], "灯亮起来以前", "邻居在屋顶画星星明信片，却想不出该写给谁。小强把尾巴绕到脚边，想起家里等它的人。", "写给家里的你", "写给明天的自己", "明信片上只有一句：今晚我也会回来。字是邻居写的，旁边歪歪的爪印是小强签的。", "它让邻居写下：明天也要看看云。回家后又把卡片推给你，决定明天一起看。", Gifts[4]),
        new(Places[1], "一张不够严肃的合照", "今天的风很轻。老板和邻居都来到屋顶，想与小强拍张合照。小强努力摆出严肃的脸，尾巴却先翘了起来。", "保持严肃", "靠近大家一点", "快门响时它刚好眨眼。照片背面写着：我们的屋顶朋友。它嘴上嫌弃，却把照片带回了家。", "它往大家中间挪了一小步。回家后，它把合照靠在你的手边，像是正式介绍了新朋友。", Gifts[5]),
        new(Places[2], "被雨打湿的长椅", "屋顶邻居提起街角花园。小强赶到时，长椅上有一只湿漉漉的纸袋，里面是园丁忘带走的种子。", "把纸袋搬到屋檐下", "去找园丁", "它一趟趟把种子拖到干燥处。园丁送它一片压好的四叶草：认真照顾别人的人，也会被照顾。", "它带园丁找回纸袋。园丁送它四叶草，它没有藏起来，而是直接摆在你的枕边。", Gifts[6]),
        new(Places[2], "给一粒种子取名字", "园丁邀请小强种一粒种子。花盆空空的，小强盯了很久。原来有些礼物，要慢慢等才会出现。", "把它叫作明天", "把它叫作一起", "它把写着明天的种子信封带回家。今晚睡前，小强又看了看花盆：明天不是催出来的。", "它选了两粒种子，一粒留在花园，一粒带回家。信封上写着一起，它把爪子轻轻搭到你手上。", Gifts[7]),
        new(Places[2], "总有一扇门为你留着", "花园终于开出第一朵花。园丁把一枚小钥匙放到小强面前：这里也有你的位置。小强却先望向回家的路。", "带一朵花回家", "邀请朋友下次再聚", "它没有摘花，只带回一片落下的花瓣和钥匙。新的地方再好，也要回家讲给你听。", "它约好下一次见面，叼起钥匙往家走。今天的故事讲完了，而你们的日子还很长。", Gifts[8])
    ];

    public StoryGame(string path)
    {
        _path = path;
        try { Data = JsonSerializer.Deserialize<StorySave>(File.ReadAllText(path)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Data = new(); }
        if (Data.Chapters is not { Length: 3 }) Data.Chapters = [0, 0, 0];
        for (var i = 0; i < 3; i++) Data.Chapters[i] = Math.Clamp(Data.Chapters[i], 0, 3);
        Data.Memories ??= [];
        Data.Memories.RemoveAll(m => m == null);
        Data.Choices ??= [];
        if (Data.Placements is not { Length: 3 }) Data.Placements = ["", "", ""];
        for (var i = 0; i < 3; i++)
            if (!Data.Memories.Any(m => m.Gift == Data.Placements[i])) Data.Placements[i] = "";
        Data.Volume = double.IsFinite(Data.Volume) ? Math.Clamp(Data.Volume, 0, 1) : 0.35;
        NormalizeV03();
        NormalizeV04();
        NormalizeV05();
        NormalizeV06();
        NormalizeV07();
        NormalizeWellbeing();
        Data.Version = 7;
        if (Data.Destination is < 0 or > 2 || Data.ReturnAt is null) Data.Destination = null;
        Data.Care = Math.Clamp(Data.Care, 0, 3);
        Data.CustomGameTitle = NormalizeGameTitle(Data.CustomGameTitle);
    }
    public static string NormalizeGameTitle(string? title)
    {
        var clean = string.Join(" ", (title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        clean = new string(clean.Where(c => !char.IsControl(c)).ToArray());
        var text = new System.Globalization.StringInfo(clean);
        return text.LengthInTextElements > 32 ? text.SubstringByTextElements(0, 32) : clean;
    }
    public void SetGameTitle(string? title) => Change(() => Data.CustomGameTitle = NormalizeGameTitle(title));
    public bool Unlocked(int place) => place == 0 || Data.Chapters[place - 1] >= 1;
    public StoryEpisode? Current => Data.Destination is int p && Data.Chapters[p] < 3 ? Episodes[p * 3 + Data.Chapters[p]] : null;
    public string Recollection
    {
        get {
            if (Data.Destination != 0) return "";
            if (Data.Chapters[0] == 1 && Data.Choices.TryGetValue(Gifts[0], out var helped))
                return helped ? "老板认出了上次帮忙找小票的小家伙，特意把针线盒放到了它够得到的地方。" : "老板记得这位有礼貌的试吃员，在柜台边留了一碟小鱼。";
            if (Data.Chapters[0] == 2 && Data.Choices.TryGetValue(Gifts[1], out var sewed))
                return sewed ? "围裙上的纽扣缝得很牢。老板拍拍针线盒：今天也拜托你了，小伙伴。" : "老板搬出上次讲故事的小凳子：等收店了，再讲一个给你听。";
            return Data.Chapters[0] > 0 ? "老板认出了熟悉的小客人，笑着招了招手。" : "";
        }
    }
    public void Care() => Change(() => { Data.Care = Math.Min(3, Data.Care + 1); });
    public void Depart(int place, DateTimeOffset now)
    {
        if (place < 0 || place > 2 || !Unlocked(place) || IsAway || BellActive || VisitActive || Data.Care == 0 || Data.Chapters[place] >= 3) return;
        Change(() => { Data.Care--; Data.Destination = place; Data.ReturnAt = now.AddSeconds(Data.Memories.Count == 0 ? 15 : 45); });
    }
    public void Resolve(bool first, DateTimeOffset now)
    {
        if (Current is not { } story || Data.ReturnAt > now) return;
        Change(() => {
            Data.Choices[story.Gift] = first;
            Data.Memories.Add(new(story.Title, first ? story.EndA : story.EndB, story.Gift, now));
            Data.Chapters[Data.Destination!.Value]++;
            Data.Bond += 3;
            Data.DisplayGift = story.Gift;
            if (Array.IndexOf(Gifts, story.Gift) is var index && index < 3)
                Data.Placements[index] = story.Gift;
            Data.Destination = null;
            Data.ReturnAt = null;
        });
    }
    public void Decorate(string gift)
    {
        if (Data.Memories.Any(m => m.Gift == gift)) Change(() => Data.DisplayGift = gift);
    }
    public void Place(string gift, int slot)
    {
        if (slot < 0 || slot > 2 || (BellUnfinished && gift == Gifts[9]) || (gift != "" && !Data.Memories.Any(m => m.Gift == gift))) return;
        Change(() => {
            if (gift != "") for (var i = 0; i < 3; i++) if (Data.Placements[i] == gift) Data.Placements[i] = "";
            Data.Placements[slot] = gift;
        });
    }
    public void SetAudio(bool muted, double volume)
    {
        if (!double.IsFinite(volume)) return;
        Change(() => { Data.Muted = muted; Data.Volume = Math.Clamp(volume, 0, 1); });
    }
    private void Change(Action action)
    {
        var before = JsonSerializer.Serialize(Data);
        try {
            action();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            if (File.Exists(_path) && !File.Exists(_path + ".pre-v07.bak")) File.Copy(_path, _path + ".pre-v07.bak");
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(_path + ".tmp", _path, true);
            LastSavedAt = DateTimeOffset.Now;
        } catch { Data = JsonSerializer.Deserialize<StorySave>(before)!; throw; }
    }
    public bool RestoreUpgradeBackup()
    {
        if (!CanRestoreUpgradeBackup) return false;
        // Validate before loading through the normalizer, which otherwise tolerates corrupt JSON.
        try {
            if (JsonSerializer.Deserialize<StorySave>(File.ReadAllText(UpgradeBackupPath)) is not { Version: <= 7 } candidate || candidate.Memories == null)
                return false;
        } catch (JsonException) { return false; }
        var restored = new StoryGame(UpgradeBackupPath).Data;
        if (File.Exists(_path)) File.Copy(_path, _path + ".before-restore-" + Guid.NewGuid().ToString("N") + ".bak");
        Change(() => Data = restored);
        return true;
    }
}
