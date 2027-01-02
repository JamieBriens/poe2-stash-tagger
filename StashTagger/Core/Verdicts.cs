namespace StashTagger.Core;

/// <summary>Craft: a base or a start worth putting currency into. Stash: currency with a tab of its own. Value: what the currency exchange pays for it. No filter gives those two.</summary>
public enum Verdict { Market, Check, Craft, Disenchant, Vendor, Stash, Value }

/// <summary>Overlay colours, taken from the measured slot backgrounds.</summary>
public static class FillColors
{
    public const double Alpha = 0.4;
    public static readonly Color NormalSlot = Color.FromArgb(3, 3, 28);
    public static readonly Color RedSlot = Color.FromArgb(42, 4, 3);

    public static Color Of(Verdict v) => v switch
    {
        Verdict.Market => Color.FromArgb(70, 205, 80),
        Verdict.Check => Color.FromArgb(235, 195, 40),
        Verdict.Craft => Color.FromArgb(255, 130, 50),
        Verdict.Stash => Color.FromArgb(60, 190, 225),
        Verdict.Value => Color.FromArgb(240, 205, 110),
        Verdict.Disenchant => Color.FromArgb(175, 80, 215),
        _ => Color.FromArgb(210, 210, 210),
    };

    /// <summary>Fill for a slot: on red ones, shifted so that it composites like the same tag on a blue one.</summary>
    public static Color Fill(Verdict v, bool red)
    {
        var c = Of(v);
        if (red)
        {
            const double k = (1 - Alpha) / Alpha;
            c = Color.FromArgb(
                Clamp(c.R + k * (NormalSlot.R - RedSlot.R)),
                Clamp(c.G + k * (NormalSlot.G - RedSlot.G)),
                Clamp(c.B + k * (NormalSlot.B - RedSlot.B)));
        }
        return Color.FromArgb((int)Math.Round(Alpha * 255), c);
    }

    private static int Clamp(double v) => (int)Math.Round(Math.Clamp(v, 0, 255));
}
