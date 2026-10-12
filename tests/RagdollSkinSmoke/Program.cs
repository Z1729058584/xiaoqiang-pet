using System.Windows;
using System.Windows.Media.Imaging;
using XiaoQiangPet.Services;

internal static class Program
{
    private static int _count;

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        _count++;
    }

    [STAThread]
    private static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var skin = PetSkinService.Get(PetSkinService.RagdollSkinId);
            Check(PetSkinService.All.Count == 4, "four selectable skins registered");
            Check(skin.Id == PetSkinService.RagdollSkinId && skin.UseDirectFrameSwap, "ragdoll skin uses direct in-memory frame swap");
            Check(skin.FrameNames.Count() == 77, "ragdoll skin exposes 77 unique animation frames");
            Check(skin.Animations.Values.All(frames => frames.Length > 0), "every pet state has an animation");
            GroundingTests();

            foreach (var frameName in skin.FrameNames)
            {
                var image = Load($"{skin.ResourceBasePath}/{frameName}.png");
                Check(image.PixelWidth == 256 && image.PixelHeight == 256, frameName + " is 256x256");
                var stride = image.PixelWidth * 4;
                var pixels = new byte[stride * image.PixelHeight];
                image.CopyPixels(pixels, stride, 0);
                Check(pixels[3] == 0 && pixels[(image.PixelWidth - 1) * 4 + 3] == 0, frameName + " has transparent top corners");
                Check(Enumerable.Range(0, image.PixelWidth * image.PixelHeight).Count(i => pixels[i * 4 + 3] > 20) > 500, frameName + " contains visible character pixels");
                var frameAlpha = Alpha(image);
                Check(OpaqueFillRatio(frameAlpha, 256, 256) >= 0.50, frameName + " has no large cutout holes in its silhouette");
                Check(MiddleBodyContinuity(frameAlpha, 256, 256) >= 0.88, frameName + " keeps the body interior opaque");
            }

            var gallery = new PetGalleryService();
            Check(gallery.ForSkin(PetSkinService.RagdollSkinId).Count == 3, "ragdoll skin has three built-in gallery photos");
            Check(gallery.TryMatchRequest("给我看看布偶猫的雨夜照片", PetSkinService.RagdollSkinId, out var rain) && rain!.Id == "ragdoll-rain", "ragdoll rain photo matches natural-language request");
            Check(PetSkinService.NormalizeSkinId("RAGDOLL") == PetSkinService.RagdollSkinId, "ragdoll skin id normalizes case-insensitively");

            var orange = PetSkinService.Get(PetSkinService.OrangeLonghairSkinId);
            Check(orange.UseDirectFrameSwap && orange.FrameNames.Count() == 89, "orange longhair has 89 preloaded frames");
            Check(orange.Animations[XiaoQiangPet.Models.PetState.Backflip].Length == 12, "backflip uses 12 distinct poses");
            foreach (var frameName in orange.FrameNames)
            {
                var image = Load($"{orange.ResourceBasePath}/{frameName}.png");
                Check(image.PixelWidth == 256 && image.PixelHeight == 256, "orange/" + frameName + " is 256x256");
                var alpha = Alpha(image);
                Check(alpha[0] == 0 && alpha[255] == 0 && alpha[255 * 256] == 0, "orange/" + frameName + " has transparent corners");
                Check(alpha.Count(value => value > 20) > 500, "orange/" + frameName + " contains visible character pixels");
                var visible = Enumerable.Range(0, alpha.Length).Where(i => alpha[i] >= 24).ToArray();
                var left = visible.Min(i => i % 256);
                var right = visible.Max(i => i % 256);
                Check(visible.Count(i => i % 256 == left) < 20 && visible.Count(i => i % 256 == right) < 20,
                    "orange/" + frameName + " has no cut-off vertical silhouette edge");
            }
            Check(gallery.ForSkin(PetSkinService.OrangeLonghairSkinId).Count == 3, "orange skin has three built-in gallery photos");
            Check(gallery.TryMatchRequest("给我看看加菲猫雨夜照片", PetSkinService.OrangeLonghairSkinId, out var orangeRain) && orangeRain!.Id == "orange-rain", "orange rain photo matches natural-language request");

            Console.WriteLine($"RAGDOLL_SKIN_SMOKE_OK {_count}");
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static BitmapImage Load(string resourcePath)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri($"pack://application:,,,/XiaoQiangPet;component/{resourcePath}");
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static void GroundingTests()
    {
        foreach (var skin in PetSkinService.All)
        {
            var idleFrame = skin.Animations[XiaoQiangPet.Models.PetState.Idle][0];
            var idleImage = Load($"{skin.ResourceBasePath}/{idleFrame}.png");
            var alpha = Alpha(idleImage);
            var contact = PetGroundingGeometry.FindGroundContactY(alpha, 256, 256);
            Check(contact is >= 220 and < 256, skin.Id + " has a valid cached ground contact");

            const double workBottom = 1080;
            var top = PetGroundingGeometry.CalculateGroundedTop(workBottom, 312, 256, contact);
            var screenContact = PetGroundingGeometry.ContactScreenY(top, 312, 256, contact);
            Check(Math.Abs(screenContact - workBottom) < 0.001, skin.Id + " ground contact lands exactly on work area bottom");
            Check(PetGroundingGeometry.ShouldSnapToGround(top - 40, workBottom, 312, 256, contact, 72), skin.Id + " snaps when dropped near ground");
            Check(!PetGroundingGeometry.ShouldSnapToGround(top - 90, workBottom, 312, 256, contact, 72), skin.Id + " stays freely positioned away from ground");

            foreach (var frameName in skin.FrameNames)
            {
                var frame = Load($"{skin.ResourceBasePath}/{frameName}.png");
                var frameContact = PetGroundingGeometry.FindGroundContactY(Alpha(frame), 256, 256);
                Check(frameContact <= contact, skin.Id + "/" + frameName + " does not extend below the cached ground plane");
            }
        }
    }

    private static byte[] Alpha(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        var alpha = new byte[converted.PixelWidth * converted.PixelHeight];
        for (var i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
        return alpha;
    }

    private static double OpaqueFillRatio(byte[] alpha, int width, int height)
    {
        var points = Enumerable.Range(0, width * height).Where(i => alpha[i] > 20).ToArray();
        if (points.Length == 0) return 0;
        var minX = points.Min(i => i % width);
        var maxX = points.Max(i => i % width);
        var minY = points.Min(i => i / width);
        var maxY = points.Max(i => i / width);
        return points.Length / (double)((maxX - minX + 1) * (maxY - minY + 1));
    }

    private static double MiddleBodyContinuity(byte[] alpha, int width, int height)
    {
        var points = Enumerable.Range(0, width * height).Where(i => alpha[i] > 20).ToArray();
        if (points.Length == 0) return 0;
        var minY = points.Min(i => i / width);
        var maxY = points.Max(i => i / width);
        var startY = minY + (int)((maxY - minY + 1) * 0.20);
        var endY = minY + (int)((maxY - minY + 1) * 0.70);
        var scores = new List<double>();
        for (var y = startY; y < endY; y++)
        {
            var xs = Enumerable.Range(0, width).Where(x => alpha[y * width + x] > 20).ToArray();
            if (xs.Length > 1) scores.Add(xs.Length / (double)(xs[^1] - xs[0] + 1));
        }
        if (scores.Count == 0) return 0;
        scores.Sort();
        return scores[scores.Count / 2];
    }
}
