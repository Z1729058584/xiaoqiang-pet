using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public static class PetSpriteScaleService
{
    public static Dictionary<string, double> Build(PetSkinDefinition skin, IReadOnlyDictionary<string, byte[]> masks)
    {
        var scales = skin.FrameNames.ToDictionary(name => name, _ => 1.0, StringComparer.Ordinal);
        var idleHeight = MedianHeight(skin.Animations[PetState.Idle], masks);
        foreach (var state in new[] { PetState.Walking, PetState.Playing, PetState.Eating })
        {
            if (!skin.Animations.TryGetValue(state, out var frames)) continue;
            var bounds = frames.Select(name => Bounds(masks[name])).ToArray();
            var medianHeight = bounds.Select(item => item.Height).Order().ElementAt(bounds.Length / 2);
            var widest = bounds.Max(item => item.Width);
            if (medianHeight == 0 || widest == 0) continue;
            var edgeLimit = frames.Min(name => MaxScaleInsideCanvas(masks[name]));
            var scale = Math.Clamp(Math.Min(Math.Min((double)idleHeight / medianHeight, 246.0 / widest), edgeLimit), 1.0, 1.27);
            foreach (var frame in frames) scales[frame] = scale;
        }
        return scales;
    }

    private static int MedianHeight(IEnumerable<string> frames, IReadOnlyDictionary<string, byte[]> masks)
    {
        var heights = frames.Select(name => Bounds(masks[name]).Height).Order().ToArray();
        return heights[heights.Length / 2];
    }

    public static (int Width, int Height) Bounds(byte[] alpha)
    {
        var minX = 256;
        var minY = 256;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < 256; y++)
        for (var x = 0; x < 256; x++)
        {
            if (alpha[y * 256 + x] < 24) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        return maxX < 0 ? (0, 0) : (maxX - minX + 1, maxY - minY + 1);
    }

    private static double MaxScaleInsideCanvas(byte[] alpha)
    {
        var minX = 256;
        var minY = 256;
        var maxX = -1;
        for (var y = 0; y < 256; y++)
        for (var x = 0; x < 256; x++)
        {
            if (alpha[y * 256 + x] < 24) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
        }
        if (maxX < 0) return 1;
        var left = minX < 128 ? 124.0 / (128 - minX) : double.MaxValue;
        var right = maxX > 128 ? 124.0 / (maxX - 128) : double.MaxValue;
        var top = minY < 256 ? 252.0 / (256 - minY) : double.MaxValue;
        return Math.Min(left, Math.Min(right, top));
    }
}
