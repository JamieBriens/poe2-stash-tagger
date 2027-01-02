namespace StashTagger.Core;

/// <summary>Things that go into a stash tab of their own with one Ctrl + click, if a tab has that affinity.</summary>
public static class StashTabs
{
    private static readonly (string Kind, string[] Words)[] ByName =
    [
        // The more particular ones first: most of these have the class Stackable Currency.
        ("Essences", ["Essence of", "Essence"]),
        ("Ritual", ["Omen of"]),
        ("Delirium", ["Distilled ", "Liquid ", "Simulacrum"]),
        ("Breach", ["Breach", "Catalyst"]),
        ("Expedition", ["Artifact", "Exotic Coinage", "Logbook"]),
        ("Abyss", ["Preserved ", "Gnawed ", "Ancient Jawbone", "Ancient Rib", "Ancient Collarbone", "Ancient Cranium", "Ancient Vertebrae", "Altered "]),
        ("Runes and soul cores", ["Rune", "Soul Core", "Idol"]),
    ];

    /// <summary>Stacks that stay in the inventory.</summary>
    public const string Keep = "Keep";
    /// <summary>A stack that hasn't been read yet, so its kind isn't known.</summary>
    public const string Unread = "Stack";

    private static readonly string[] Socketables = ["Socketable", "Rune", "Soul Core", "Augment", "Idol"];

    public static IReadOnlyList<string> Kinds { get; } = ["Currency", .. ByName.Select(k => k.Kind), "Gems", "Fragments and keys"];

    /// <summary>Null for gear, and anything else that isn't currency of some sort.</summary>
    public static string? KindOf(ParsedItem item)
    {
        bool Class(string word) => item.ItemClass.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (item.Name == "Scroll of Wisdom") return Keep;
        if (Class("Gem")) return "Gems";
        if (Socketables.Any(Class)) return "Runes and soul cores";
        if (Class("Omen")) return "Ritual";
        if (!Class("Currency") && !Class("Fragment") && !Class("Key") && item.Rarity != "Currency") return null;
        return ByName.FirstOrDefault(k => k.Words.Any(w => item.Name.Contains(w, StringComparison.OrdinalIgnoreCase))).Kind
               ?? (Class("Fragment") || Class("Key") ? "Fragments and keys" : "Currency");
    }
}

/// <summary>What the picture alone says about a slot.</summary>
public enum StackSign { None, Number, Gem }

/// <summary>
/// The white number in the top left corner that the game puts on every stack, even a stack of one. Nothing else has it,
/// so currency is known for what it is before it was ever read.
/// </summary>
public static class StackNumber
{
    // Bright art can run into the number, but the number is whiter than it and has a dark shadow around it.
    private const double Dark = 0.6; // 0.45 to 0.75 find the same real numbers, and no wrong ones
    private static readonly int[] Whites = [95, 130, 160, 190, 215];

    /// <summary>With a window open that won't take an item, such as Disenchant, the game shows it in grey, and its white is this much of white.</summary>
    private const double DimWhite = 0.58;

    public static bool Has(PixelImage image, RectangleF cell)
    {
        var light = Dimmed(image, cell) ? DimWhite : 1;
        return Whites.Any(w => Has(image, cell, w, light < 1 || w != Whites[0], light));
    }

    /// <summary>Shown in grey, with nothing as bright as a number or numeral is otherwise.</summary>
    public static bool Dimmed(PixelImage image, RectangleF cell)
    {
        var inset = cell.Width * 0.08f;
        int seen = 0, coloured = 0;
        for (var y = Math.Max(0, (int)(cell.Top + inset)); y < Math.Min(image.Height, cell.Bottom - inset); y++)
            for (var x = Math.Max(0, (int)(cell.Left + inset)); x < Math.Min(image.Width, cell.Right - inset); x++)
            {
                var (r, g, b) = image.Rgb(x, y);
                int most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b));
                if (least > 190) return false;
                if (most <= 60) continue; // the slot's own background
                seen++;
                if (most - least > 25) coloured++;
            }
        return seen > 0 && coloured <= seen * 0.03;
    }

    /// <summary>
    /// The white Roman numeral in the bottom right corner of a gem. Gems that don't stack have no number. A waystone's numeral is red.
    /// </summary>
    public static bool Numeral(PixelImage image, RectangleF cell)
    {
        var p = cell.Width;
        var light = Dimmed(image, cell) ? DimWhite : 1;
        // Its last letter. Measured: from 0.66 to 0.85 of the slot from the top, ending at 0.85 to 0.92 from the left.
        var corner = new RectangleF(cell.X + p * 0.55f, cell.Y + p * 0.55f, p, p);
        return Whites.Any(w => Shape(image, corner, w, true, light, 0.42, 0.37, 1, (left, right, top, bottom) =>
            right >= p * 0.27 && right <= p * 0.39 && top >= p * 0.07 && top <= p * 0.15 && bottom >= p * 0.25 && bottom <= p * 0.33
            && right - left >= p * 0.015 && right - left <= p * 0.2));
    }

    private static bool Has(PixelImage image, RectangleF cell, int white, bool shadow, double light)
    {
        var p = cell.Width;
        // Measured: from about 0.10 (6 and 8: 0.06) to between 0.25 and 0.31 of the slot from the top, and 0.10 or a little more from the left.
        return Shape(image, cell, white, shadow, light, 0.34, 0.42, 0.6, (left, right, top, bottom) =>
            left >= p * 0.05 && left <= p * 0.18 && top >= p * 0.045 && top <= p * 0.14 && bottom >= p * 0.22 && bottom <= p * 0.325 && right - left <= p * 0.2);
    }

    /// <summary>One white shape of the right size, in the right place, not running into anything.</summary>
    private static bool Shape(PixelImage image, RectangleF cell, int white, bool shadow, double light, double wide, double high, double starts, Func<int, int, int, int, bool> fits)
    {
        var p = cell.Width;
        int x0 = (int)Math.Round(cell.X), y0 = (int)Math.Round(cell.Y), w = (int)(p * wide), h = (int)(p * high);
        if (x0 < 0 || y0 < 0 || x0 + w >= image.Width || y0 + h >= image.Height) return false;
        int Level(int x, int y)
        {
            var (r, g, b) = image.Rgb(Math.Max(0, x0 + x), Math.Max(0, y0 + y));
            return Math.Min(r, Math.Min(g, b));
        }
        bool White(int x, int y)
        {
            var (r, g, b) = image.Rgb(x0 + x, y0 + y);
            return Math.Min(r, Math.Min(g, b)) >= white * light && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 25;
        }
        var seen = new bool[w, h];
        var shape = new List<Point>();
        bool Shadowed()
        {
            var inside = shape.ToHashSet();
            var near = shape.SelectMany(p => Around(p, 1)).ToHashSet();
            var ring = near.SelectMany(p => Around(p, 1)).Where(p => !near.Contains(p)).ToHashSet();
            return shape.Max(p => Level(p.X, p.Y)) >= 225 * light && ring.Count(Dim) >= ring.Count * Dark;
            // Art in grey is lighter than the same art in colour by this measure, so there the thin shadow itself counts too.
            bool Dim(Point p) => light == 1 ? Level(p.X, p.Y) < 90
                : Level(p.X, p.Y) < 72 || Around(p, 1).Any(q => near.Contains(q) && !inside.Contains(q) && Level(q.X, q.Y) < 60);
        }
        static IEnumerable<Point> Around(Point p, int far) =>
            from dx in Enumerable.Range(-far, 2 * far + 1) from dy in Enumerable.Range(-far, 2 * far + 1) select new Point(p.X + dx, p.Y + dy);
        for (var x = 0; x < w * starts; x++)
            for (var y = 0; y < h; y++)
            {
                if (seen[x, y] || !White(x, y)) continue;
                int left = x, right = x, top = y, bottom = y;
                var next = new Stack<Point>([new Point(x, y)]);
                seen[x, y] = true;
                shape.Clear();
                while (next.TryPop(out var at))
                {
                    shape.Add(at);
                    (left, right, top, bottom) = (Math.Min(left, at.X), Math.Max(right, at.X), Math.Min(top, at.Y), Math.Max(bottom, at.Y));
                    for (var dx = -1; dx <= 1; dx++)
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            var (nx, ny) = (at.X + dx, at.Y + dy);
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h || seen[nx, ny] || !White(nx, ny)) continue;
                            seen[nx, ny] = true;
                            next.Push(new Point(nx, ny));
                        }
                }
                if (fits(left, right, top, bottom) && (!shadow || Shadowed())) return true;
            }
        return false;
    }
}

/// <summary>
/// What a slot's picture looks like, small enough to keep and compare: 10 x 10 average colours with the slot's own
/// background as black, leaving out the corner with the stack size.
/// </summary>
public static class IconPrint
{
    private const int Side = 10;
    public const int Length = Side * Side * 3;

    public static byte[] Take(PixelImage image, RectangleF cell)
    {
        var print = new byte[Length];
        var inset = cell.Width * 0.08f; // the border and the light the game puts on the slot the mouse is on
        var step = (cell.Width - 2 * inset) / Side;
        var background = StackNumber.Dimmed(image, cell) ? 30 : 40; // blue, red or green
        for (var row = 0; row < Side; row++)
            for (var col = 0; col < Side; col++)
            {
                if (row < 4 && col < 5) continue;
                int r = 0, g = 0, b = 0, n = 0;
                for (var y = (int)(cell.Top + inset + row * step); y < (int)(cell.Top + inset + (row + 1) * step); y++)
                    for (var x = (int)(cell.Left + inset + col * step); x < (int)(cell.Left + inset + (col + 1) * step); x++, n++)
                    {
                        if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) continue;
                        var p = image.Rgb(x, y);
                        if (Math.Max(p.R, Math.Max(p.G, p.B)) <= background) continue;
                        (r, g, b) = (r + p.R, g + p.G, b + p.B);
                    }
                if (n == 0) continue;
                var at = (row * Side + col) * 3;
                (print[at], print[at + 1], print[at + 2]) = ((byte)(r / n), (byte)(g / n), (byte)(b / n));
            }
        return print;
    }

    /// <summary>The same picture with one of them shown in grey: how the light is spread, whatever its colour and strength. 1 when the first isn't grey.</summary>
    public static double GreyDifference(byte[] grey, byte[] other)
    {
        static double Light(byte[] p, int i) => 0.25 * p[i] + 0.6 * p[i + 1] + 0.15 * p[i + 2];
        double a = 0, b = 0, apart = 0, colour = 0;
        for (var i = 0; i < Length; i += 3)
        {
            colour += Math.Max(grey[i], Math.Max(grey[i + 1], grey[i + 2])) - Math.Min(grey[i], Math.Min(grey[i + 1], grey[i + 2]));
            (a, b) = (a + Light(grey, i), b + Light(other, i));
        }
        if (a < Side * Side * 2 || b < Side * Side * 2 || colour > a * 0.2) return 1; // the edges keep a little of the background's blue
        for (var i = 0; i < Length; i += 3) apart += Math.Abs(Light(grey, i) / a - Light(other, i) / b);
        return apart;
    }

    /// <summary>Mean difference as a share of how bright the two are; 0 is the same picture.</summary>
    public static double Difference(byte[] a, byte[] b)
    {
        double apart = 0, light = 0;
        for (var i = 0; i < Length; i++) (apart, light) = (apart + Math.Abs(a[i] - b[i]), light + a[i] + b[i]);
        return light < Length * 4 ? 1 : 2 * apart / light; // next to nothing there: never the same as anything
    }
}

/// <summary>Icons of currency that was read before, so a later picture of the inventory can label it without reading each one.</summary>
public sealed class IconMemory
{
    public sealed record Icon(string Name, string Kind, byte[] Print);

    private const string WisdomScroll = "AAAAAAAAAAAAAAAAAAAAgYaRkpifVFddJyc5AAAAAAAAAAAAAAAAAAAAAAAAYm51VV5nPUJJcW5qe3ZuAAAAAAAAAAAAAAAAAAAAVWh5RVJnUFpkQ0VGMy0tAAAAAAAAAAAAAAAAAAAAlqq6dIKVb3iDb3NzRUFCAAAAb3R5orfAmrHAhJmobHyMY29+goqUYGVnJio2PkdRiJWemau4d4iWW2x4ZHF8aXN4UVhbLjQ3KCs4TVRcf4uUanuINERRYG98Ymx1ZWxsQkdKKy82AAAAPkNTOEFPUGBteIiXdISWbHSCTlNSMTQxAAAAAAAAAAAAAAAANUNUTl5rT19rVl1gPD86AAAAAAAAAAAAAAAAAAAAAAAANztLO0BPQkhNOj0+AAAAAAAAAAAA";
    private const double Same = 0.16;
    private const double SameGrey = 0.25; // measured: 0.11 to 0.19 for the same, from 0.4 for most others
    private const int PerName = 4, Most = 800;
    private readonly List<Icon> _icons = [];
    private readonly Action<string>? _keep;

    public IconMemory(string? kept = null, Action<string>? keep = null)
    {
        _keep = keep;
        _icons.Add(new Icon("Scroll of Wisdom", StashTabs.Keep, Convert.FromBase64String(WisdomScroll)));
        try { if (kept != null) _icons.AddRange((System.Text.Json.JsonSerializer.Deserialize<List<Icon>>(kept) ?? []).Where(i => i is not { Kind: StashTabs.Keep, Name: "Scroll of Wisdom" } && i is { Name: not null, Kind: not null, Print.Length: IconPrint.Length })); }
        catch (System.Text.Json.JsonException) { } // learnt again in no time
    }

    public int Count => _icons.Count;

    public Icon? Find(byte[] print) => Nearest(i => IconPrint.Difference(i.Print, print), Same) ?? Nearest(i => IconPrint.GreyDifference(print, i.Print), SameGrey);

    private Icon? Nearest(Func<Icon, double> apart, double same) =>
        _icons.Select(i => (Icon: i, Apart: apart(i))).Where(x => x.Apart < same).OrderBy(x => x.Apart).FirstOrDefault().Icon;

    public void Learn(string name, string kind, byte[] print)
    {
        if (IconPrint.Difference(print, print) > 0 || Find(print)?.Name == name || _icons.Count >= Most) return;
        // A wrong one from a slot that had changed would stay wrong for ever, so the newest reading wins.
        _icons.RemoveAll(i => i.Name != name && IconPrint.Difference(i.Print, print) < Same / 2);
        if (_icons.Count(i => i.Name == name) >= PerName) _icons.Remove(_icons.First(i => i.Name == name));
        _icons.Add(new Icon(name, kind, print));
        _keep?.Invoke(System.Text.Json.JsonSerializer.Serialize(_icons));
    }

    /// <summary>Gear was read where this icon was thought to be currency.</summary>
    public void Forget(byte[] print)
    {
        if (_icons.RemoveAll(i => IconPrint.Difference(i.Print, print) < Same) > 0) _keep?.Invoke(System.Text.Json.JsonSerializer.Serialize(_icons));
    }
}
