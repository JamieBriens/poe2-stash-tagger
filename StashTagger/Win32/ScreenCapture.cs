using System.ComponentModel;
using System.Drawing.Imaging;
using StashTagger.Core;

namespace StashTagger.Win32;

internal sealed class ScreenCapture(GameWindow game, Action before) : IScreenSource
{
    public PixelImage? Capture()
    {
        if (!game.IsForeground()) return null;
        before(); // our own hints beside the mouse would be in it
        var area = game.Client;
        try
        {
            using var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
                g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
            return PixelImage.FromBitmap(bitmap);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
