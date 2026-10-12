namespace XiaoQiangPet.Services;

public static class PetGroundingGeometry
{
    public static int FindGroundContactY(byte[] alpha, int width, int height, byte threshold = 24)
    {
        if (width <= 0 || height <= 0 || alpha.Length < width * height) return Math.Max(0, height - 1);
        for (var y = height - 1; y >= 0; y--)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                if (alpha[row + x] >= threshold) return y;
            }
        }
        return height - 1;
    }

    public static double CalculateGroundedTop(
        double workAreaBottom,
        double windowHeight,
        double visualHeight,
        int groundContactY) =>
        workAreaBottom - (windowHeight - visualHeight) - groundContactY - 1;

    public static double ContactScreenY(
        double windowTop,
        double windowHeight,
        double visualHeight,
        int groundContactY) =>
        windowTop + (windowHeight - visualHeight) + groundContactY + 1;

    public static bool ShouldSnapToGround(
        double windowTop,
        double workAreaBottom,
        double windowHeight,
        double visualHeight,
        int groundContactY,
        double snapDistance) =>
        ContactScreenY(windowTop, windowHeight, visualHeight, groundContactY) >= workAreaBottom - snapDistance;
}
