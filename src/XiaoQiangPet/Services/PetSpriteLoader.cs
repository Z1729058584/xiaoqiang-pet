using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XiaoQiangPet.Services;

public sealed record PetSpriteSet(Dictionary<string, BitmapImage> Images,
    Dictionary<string, byte[]> AlphaMasks, int GroundContactY,
    Dictionary<string, double> FrameScales);

public static class PetSpriteLoader
{
    public static PetSpriteSet Load(PetSkinDefinition skin, CancellationToken cancellationToken = default)
    {
        var timer = Stopwatch.StartNew();
        var images = new Dictionary<string, BitmapImage>();
        var masks = new Dictionary<string, byte[]>();
        var pixels = new byte[256 * 256 * 4];
        foreach (var name in skin.FrameNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri($"pack://application:,,,/XiaoQiangPet;component/{skin.ResourceBasePath}/{name}.png");
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            if (image.PixelWidth != 256 || image.PixelHeight != 256)
                throw new InvalidOperationException("Pet sprites must be 256x256.");
            images[name] = image;
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(pixels, 256 * 4, 0);
            var alpha = new byte[256 * 256];
            for (var i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
            masks[name] = alpha;
        }
        var groundFrame = skin.Animations[Models.PetState.Idle][0];
        var contact = PetGroundingGeometry.FindGroundContactY(masks[groundFrame], 256, 256);
        PetRuntimeDiagnostics.Record($"skin-loaded={skin.Id} frames={images.Count} ms={timer.ElapsedMilliseconds}");
        return new PetSpriteSet(images, masks, contact, PetSpriteScaleService.Build(skin, masks));
    }
}
