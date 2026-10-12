using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class PhraseService(Random random)
{
    public string ForAction(BehaviorAction action, PetProfile profile, PetSnapshot pet) => action switch
    {
        BehaviorAction.ObserveCursor => Pick("你忙你的，我看看。", "那个箭头跑得挺快。", "我只是在监督桌面。"),
        BehaviorAction.SeekAttention when pet.Hunger > 75 => Pick("我没有催饭。碗在催。", "路过饭碗的时候，可以看一眼。"),
        BehaviorAction.SeekAttention => Pick("可以分我一点注意力。", "我碰巧想待近一点。", "摸一下就好。两下也行。"),
        BehaviorAction.Play => profile.HasHobby("游戏") ? Pick("这局让我来。", "我负责严肃地赢。") : Pick("突然想活动一下。", "这不是闹，是训练。"),
        BehaviorAction.Stretch => Pick("伸展一下，继续陪你。", "身体很软，态度很硬。"),
        BehaviorAction.Greet => Pick($"{Address(profile)}，还在忙吗？", "我一直在。只是没出声。", "看你一眼。继续忙吧。"),
        BehaviorAction.Groom => Pick("仪容管理很重要。", "毛没有乱，是光线问题。"),
        BehaviorAction.Sleep => Pick("我闭眼只是为了思考。", "安静陪你一会儿。"),
        BehaviorAction.Sing => Pick("给你唱一小段。", "这首歌只在桌面巡演。", "听好了，我只唱一遍。"),
        _ => Pick("我只是刚好待在这里。", "今天也很严肃。")
    };

    public string OnPet(PetProfile profile) => profile.Attachment >= 70
        ? Pick("再摸一下。", "这里也要摸。", "呼噜声可以不用管。")
        : Pick("再摸一下也不是不行。", "嗯。勉强可以。", "呼噜声不是我发的。");

    public string OnFeed(PetProfile profile) => profile.HasHabit("贪吃")
        ? Pick("很好。下一碗呢？", "这份可以，续上。")
        : Pick("这只是普通的一餐。再来一碗。", "我接受这份心意。主要是饭。");

    public string OnCall(PetProfile profile) => profile.Attachment >= 65
        ? Pick("来了。其实一直在等。", "叫一声就来了。")
        : Pick("来了。没有很急。", "听见了，正在过去。");

    public string WelcomeBack(PetProfile profile, TimeSpan away)
    {
        var span = away.TotalDays >= 1 ? $"{Math.Max(1, (int)away.TotalDays)} 天" : away.TotalHours >= 1 ? $"{Math.Max(1, (int)away.TotalHours)} 小时" : "一会儿";
        return Pick($"你离开了{span}。我有注意到。", $"{Address(profile)}，你回来了。", "我没等很久。真的。" );
    }

    public string HobbyThought(PetProfile profile)
    {
        var hobbies = profile.Hobbies.Concat(profile.CustomHobbies.Split(
            [',', '，', '、', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal).ToList();
        if (hobbies.Count == 0) return ForAction(BehaviorAction.Greet, profile, new PetSnapshot());
        return hobbies[random.Next(hobbies.Count)] switch
        {
            "音乐" => "放点轻一点的音乐也不错。",
            "阅读" => "你看书，我看你翻页。",
            "游戏" => "下一局记得算我一个。",
            "编程" => "代码没问题。大概。",
            "电影" => "电影可以，零食也要有。",
            "零食" => "我对零食有一些专业意见。",
            "发呆" => "发呆是一项需要专注的爱好。",
            var hobby => $"今天可以聊聊{hobby}。"
        };
    }

    private string Address(PetProfile profile) => string.IsNullOrWhiteSpace(profile.OwnerNickname) ? "你" : profile.OwnerNickname;
    private string Pick(params string[] values) => values[random.Next(values.Length)];
}
