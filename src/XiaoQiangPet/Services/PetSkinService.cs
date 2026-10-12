using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed record PetSkinDefinition(
    string Id,
    string Name,
    string Description,
    string ResourceBasePath,
    IReadOnlyDictionary<PetState, string[]> Animations,
    IReadOnlyDictionary<PetState, double> FrameRates,
    string[] BlinkFrames,
    double BlinkFrameDurationSeconds,
    bool UseDirectFrameSwap)
{
    public string PreviewFrame => Animations[PetState.Idle][0];

    public IEnumerable<string> FrameNames => Animations.Values
        .SelectMany(frames => frames)
        .Concat(BlinkFrames)
        .Distinct(StringComparer.Ordinal);

    public double GetFrameRate(PetState state) => FrameRates.TryGetValue(state, out var rate) ? rate : 1.0;
}

public static class PetSkinService
{
    public const string DefaultSkinId = "xiaoqiang";
    public const string BlueWhiteFemaleSkinId = "blue-white-female";
    public const string RagdollSkinId = "ragdoll";

    private static string[] Frames(string prefix, int count) =>
        Enumerable.Range(0, count).Select(index => $"{prefix}_{index}").ToArray();

    private static readonly PetSkinDefinition DefaultSkin = new(
        DefaultSkinId,
        "小强原皮肤",
        "灰蓝英短，脸很严肃，心很软。",
        "Assets/Sprites",
        new Dictionary<PetState, string[]>
        {
            [PetState.Idle] = ["idle_0"],
            [PetState.Walking] = Frames("walk_v2", 8),
            [PetState.Following] = Frames("walk_v2", 8),
            [PetState.Petted] = ["pet_0"],
            [PetState.Dragged] = ["drag_0"],
            [PetState.Landing] = ["idle_0"],
            [PetState.Eating] = ["eat_0"],
            [PetState.Grooming] = ["groom_0"],
            [PetState.Sleeping] = ["sleep_0", "sleep_0", "sleep_1", "sleep_0"],
            [PetState.Watching] = ["idle_0"],
            [PetState.SeekingAttention] = ["pet_0"],
            [PetState.Playing] = ["walk_2", "walk_3", "walk_0", "walk_3"],
            [PetState.Stretching] = ["groom_0"],
            [PetState.Singing] = ["idle_0", "pet_0", "idle_1", "pet_0"]
        },
        new Dictionary<PetState, double>
        {
            [PetState.Sleeping] = 1.2,
            [PetState.Singing] = 2.2
        },
        ["idle_1"],
        1.4,
        false);

    private static readonly PetSkinDefinition BlueWhiteFemaleSkin = new(
        BlueWhiteFemaleSkinId,
        "蓝白母猫",
        "蓝灰背影、白脸颊和白爪，温柔里保留一点认真。",
        "Assets/Skins/BlueWhiteFemale",
        new Dictionary<PetState, string[]>
        {
            [PetState.Idle] = ["idle_0", "idle_1"],
            [PetState.Walking] = Frames("walk", 8),
            [PetState.Following] = Frames("walk", 8),
            [PetState.Petted] = Frames("petted", 6),
            [PetState.Dragged] = Frames("drag", 3),
            [PetState.Landing] = Frames("land", 5),
            [PetState.Eating] = Frames("eat", 7),
            [PetState.Grooming] = Frames("groom", 8),
            [PetState.Sleeping] = Frames("sleep", 6),
            [PetState.Watching] = Frames("watching", 4),
            [PetState.SeekingAttention] = Frames("petted", 6),
            [PetState.Playing] = Frames("playing", 8),
            [PetState.Stretching] = Frames("stretch", 6),
            [PetState.Singing] = Frames("sing", 8)
        },
        new Dictionary<PetState, double>
        {
            [PetState.Idle] = 1.4,
            [PetState.Petted] = 8.3,
            [PetState.Dragged] = 8.0,
            [PetState.Landing] = 11.0,
            [PetState.Eating] = 7.7,
            [PetState.Grooming] = 7.7,
            [PetState.Sleeping] = 2.8,
            [PetState.Watching] = 3.8,
            [PetState.SeekingAttention] = 8.3,
            [PetState.Stretching] = 8.3,
            [PetState.Singing] = 9.5,
            [PetState.Playing] = 5
        },
        Frames("idle", 8).Skip(2).ToArray(),
        0.11,
        true);

    private static readonly PetSkinDefinition RagdollSkin = new(
        RagdollSkinId,
        "布偶猫",
        "奶油白长毛、海豹双色面罩和蓝眼睛，安静黏人。",
        "Assets/Skins/Ragdoll",
        new Dictionary<PetState, string[]>
        {
            [PetState.Idle] = ["idle_0", "idle_1"],
            [PetState.Walking] = Frames("walk", 8),
            [PetState.Following] = Frames("walk", 8),
            [PetState.Petted] = Frames("petted", 6),
            [PetState.Dragged] = Frames("drag", 3),
            [PetState.Landing] = Frames("land", 5),
            [PetState.Eating] = Frames("eat", 7),
            [PetState.Grooming] = Frames("groom", 8),
            [PetState.Sleeping] = Frames("sleep", 6),
            [PetState.Watching] = Frames("watching", 4),
            [PetState.SeekingAttention] = Frames("petted", 6),
            [PetState.Playing] = Frames("playing", 8),
            [PetState.Stretching] = Frames("stretch", 6),
            [PetState.Singing] = Frames("sing", 8)
        },
        new Dictionary<PetState, double>
        {
            [PetState.Idle] = 1.4,
            [PetState.Petted] = 8.3,
            [PetState.Dragged] = 8.0,
            [PetState.Landing] = 11.0,
            [PetState.Eating] = 7.7,
            [PetState.Grooming] = 7.7,
            [PetState.Sleeping] = 2.8,
            [PetState.Watching] = 3.8,
            [PetState.SeekingAttention] = 8.3,
            [PetState.Stretching] = 8.3,
            [PetState.Singing] = 9.5,
            [PetState.Playing] = 5
        },
        Frames("idle", 8).Skip(2).ToArray(),
        0.11,
        true);

    public const string OrangeLonghairSkinId = "orange-longhair";

    private static readonly PetSkinDefinition OrangeLonghairSkin = new(
        OrangeLonghairSkinId, "长毛加菲猫", "橘色蓬松长毛、圆扁脸和琥珀眼睛，慵懒又爱撒娇。",
        "Assets/Skins/OrangeLonghair",
        new Dictionary<PetState, string[]>(RagdollSkin.Animations.ToDictionary(item => item.Key, item => item.Value))
        {
            [PetState.Backflip] = Frames("backflip", 12)
        },
        new Dictionary<PetState, double>(RagdollSkin.FrameRates.ToDictionary(item => item.Key, item => item.Value))
        {
            [PetState.Backflip] = 10
        },
        Frames("idle", 8).Skip(2).ToArray(), 0.11, true);

    public static IReadOnlyList<PetSkinDefinition> All { get; } = [DefaultSkin, BlueWhiteFemaleSkin, RagdollSkin, OrangeLonghairSkin];

    public static string NormalizeSkinId(string? skinId) => Get(skinId).Id;

    public static PetSkinDefinition Get(string? skinId) => All.FirstOrDefault(
        skin => string.Equals(skin.Id, skinId?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? DefaultSkin;
}
