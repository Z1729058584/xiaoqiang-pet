using System.Windows.Media.Imaging;

namespace XiaoQiangPet.Models;

public sealed class PetGalleryItem
{
    public required string Id { get; init; }
    public required string SkinId { get; init; }
    public required string Title { get; init; }
    public required string Caption { get; init; }
    public required string ResourcePath { get; init; }
    public required IReadOnlyList<string> Keywords { get; init; }
    public required BitmapImage Image { get; init; }
}
