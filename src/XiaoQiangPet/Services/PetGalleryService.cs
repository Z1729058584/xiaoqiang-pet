using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class PetGalleryService
{
    private const string DefaultSkin = "default";
    private readonly IReadOnlyList<PetGalleryItem> _items;

    public PetGalleryService()
    {
        _items =
        [
            Item("xiaoqiang-window", DefaultSkin, "窗边暖阳", "阳光落进小窝，严肃的脸也被照得很柔软。", "xiaoqiang-window.png", "美照", "单猫", "窗边", "阳光", "小窝"),
            Item("xiaoqiang-rain", DefaultSkin, "雨夜留灯", "毛擦干了，灯还为它亮着，窗外的雨也慢慢安静下来。", "xiaoqiang-rain.png", "雨夜", "下雨", "留灯", "纸条", "铃铛", "故事"),
            Item("xiaoqiang-rooftop", DefaultSkin, "屋顶朋友", "快门响起时，朋友们都靠近了一点。", "xiaoqiang-rooftop.png", "合照", "屋顶", "朋友", "游戏", "花园", "鱼店"),
            Item("bluewhite-window", "blue-white-female", "窗边暖阳", "团团坐在熟悉的窗边，把今天的光收藏起来。", "bluewhite-window.png", "美照", "单猫", "窗边", "阳光", "小窝"),
            Item("bluewhite-rain", "blue-white-female", "雨夜留灯", "雨点敲着玻璃，屋里的灯和陪伴都没有离开。", "bluewhite-rain.png", "雨夜", "下雨", "留灯", "纸条", "铃铛", "故事"),
            Item("bluewhite-rooftop", "blue-white-female", "屋顶朋友", "屋顶的风很轻，大家终于拍下了这张合照。", "bluewhite-rooftop.png", "合照", "屋顶", "朋友", "游戏", "花园", "鱼店"),
            Item("ragdoll-window", PetSkinService.RagdollSkinId, "窗边暖阳", "蓝眼睛映着窗外的光，它安静地把这一刻留给你。", "ragdoll-window.png", "美照", "单猫", "窗边", "阳光", "小窝", "布偶"),
            Item("ragdoll-rain", PetSkinService.RagdollSkinId, "雨夜留灯", "雨声落在玻璃上，它守着暖灯，也守着今晚的故事。", "ragdoll-rain.png", "雨夜", "下雨", "留灯", "故事", "布偶"),
            Item("ragdoll-rooftop", PetSkinService.RagdollSkinId, "屋顶朋友", "风吹起蓬松的尾巴，朋友们在屋顶留下了一张合照。", "ragdoll-rooftop.png", "合照", "屋顶", "朋友", "游戏", "花园", "鱼店", "布偶"),
            Item("orange-window", PetSkinService.OrangeLonghairSkinId, "窗边暖阳", "橘色长毛被阳光照得蓬松，它眯着眼守着窗边。", "orange-window.png", "美照", "单猫", "窗边", "阳光", "加菲"),
            Item("orange-rain", PetSkinService.OrangeLonghairSkinId, "雨夜留灯", "雨落下来时，它守在暖灯旁，等你一起听完故事。", "orange-rain.png", "雨夜", "下雨", "留灯", "故事", "加菲"),
            Item("orange-rooftop", PetSkinService.OrangeLonghairSkinId, "屋顶朋友", "夜风吹乱了长毛，朋友们挤在一起拍下这张合照。", "orange-rooftop.png", "合照", "屋顶", "朋友", "游戏", "花园", "加菲")
        ];
    }

    public IReadOnlyList<PetGalleryItem> ForSkin(string? skinId)
    {
        var normalized = skinId?.Trim().ToLowerInvariant() switch
        {
            PetSkinService.BlueWhiteFemaleSkinId => PetSkinService.BlueWhiteFemaleSkinId,
            PetSkinService.RagdollSkinId => PetSkinService.RagdollSkinId,
            PetSkinService.OrangeLonghairSkinId => PetSkinService.OrangeLonghairSkinId,
            _ => DefaultSkin
        };
        return _items.Where(item => item.SkinId == normalized).ToArray();
    }

    public bool TryMatchRequest(string input, string? skinId, out PetGalleryItem? match)
    {
        match = null;
        if (string.IsNullOrWhiteSpace(input) || !Regex.IsMatch(input, @"照片|美照|合照|相片|图片|看看|发.*张|来.*张")) return false;
        var items = ForSkin(skinId);
        match = items
            .Select(item => new { Item = item, Score = item.Keywords.Count(input.Contains) + (input.Contains(item.Title, StringComparison.OrdinalIgnoreCase) ? 3 : 0) })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Id)
            .FirstOrDefault()?.Item;
        return match is not null;
    }

    private static PetGalleryItem Item(string id, string skinId, string title, string caption, string file, params string[] keywords)
    {
        var path = $"Assets/Gallery/{file}";
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/XiaoQiangPet;component/{path}");
        image.EndInit();
        image.Freeze();
        return new PetGalleryItem { Id = id, SkinId = skinId, Title = title, Caption = caption, ResourcePath = path, Keywords = keywords, Image = image };
    }
}
