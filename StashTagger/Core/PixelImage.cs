using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace StashTagger.Core;

/// <summary>A captured or loaded picture as plain 0xAARRGGBB pixels.</summary>
public sealed class PixelImage(int width, int height, int[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int[] Pixels { get; } = pixels;

    public (int R, int G, int B) Rgb(int x, int y)
    {
        var p = Pixels[y * Width + x];
        return ((p >> 16) & 255, (p >> 8) & 255, p & 255);
    }

    /// <summary>False where something of ours was drawn over it, so what the game shows there isn't known.</summary>
    public bool Known(int x, int y) => Pixels[y * Width + x] >>> 24 != 0;

    public static PixelImage FromBitmap(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new int[bitmap.Width * bitmap.Height];
            for (var y = 0; y < bitmap.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * bitmap.Width, bitmap.Width);
            return new PixelImage(bitmap.Width, bitmap.Height, pixels);
        }
        finally { bitmap.UnlockBits(data); }
    }

    public static PixelImage Load(string path)
    {
        using var bitmap = new Bitmap(path);
        return FromBitmap(bitmap);
    }
}
