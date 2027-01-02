namespace StashTagger.Core;

/// <summary>What is in a slot of the currency tab.</summary>
/// <param name="Name">Empty when it isn't known.</param>
/// <param name="Count">0 when the number couldn't be read for certain.</param>
public sealed record Stack(string Name, int Count, RectangleF At);

/// <summary>
/// The game's currency tab, where every currency has a place of its own. Read from a picture: the place says which
/// currency it is, its look confirms that, and the number is compared with the game's own digits.
/// </summary>
public static class CurrencyTab
{
    /// <summary>A slot's top left corner for a client 1125 pixels high, and its look: average colours of 5 x 5 parts, without the corner with the number.</summary>
    private sealed record Place(string Name, int X, int Y, string Look)
    {
        public byte[] Colours { get; } = Convert.FromBase64String(Look);
    }

    private static readonly Place[] Places =
    [
        new("Orb of Transmutation", 38, 197, "LEFiBAUcRXSnGCI7IS1DHC1MH06IO3CnPWGOFxssHjBGIkBqDSVEFy5KBgUcJSs+FB4qEBYkCQsg"),
        new("Greater Orb of Transmutation", 102, 197, "KjtaBwYcRXSnFR41JjVKGipLIlOKPnGnNlaAHiAyHjBKHjxoDylGRVFiCAgdJCw/FB8oEBgkMjI+"),
        new("Perfect Orb of Transmutation", 165, 197, "Lz5eDQkeRXSnGiA3KDRHGSxIIlGLPXGkO1yHHyAxHzFIHj9qKDxRR1RkDgscJis9FR8qKCs1NzU/"),
        new("Orb of Augmentation", 38, 267, "L0+ECAkkNlB1ERQqTWmLS3WqQ2GLLD9dExUuGB44UG6aOFByHS1EDhEuBQMcCwskFRw1HR4zCwoj"),
        new("Greater Orb of Augmentation", 102, 267, "K0h6CgshMkZqERMoVneZQm2hSGSOLz5fDxEqHSE8VHWkNEtrHytAPkJSCAcbDw8nFhwzHyM1MzQ/"),
        new("Perfect Orb of Augmentation", 165, 267, "Kkx9DgwjM0tvEhMlVXKTRXGjRGKOMT9fFBQtHiM6U3KhNkxuMz1JQUNTDQgdExEhGR4yLi87NzZC"),
        new("Regal Orb", 38, 337, "UklMEQ4iiXpmY1RFQU92RF2GWFJTclw8TjwvOEZvRWKOR0VOZFA0OzArCAwlDBAjFhMbRDUpDgwd"),
        new("Greater Regal Orb", 102, 337, "U0lKEQ0fiXhlXE9ASFZ9RVuCWFJLcVo7RTosPk56RF+MTEZOYE8yS0ZHDRApDg8iHBYdQjYoNjQ/"),
        new("Perfect Regal Orb", 165, 337, "U0lKEQ0fiXhlXE9ASFZ9RVuCWFJLcVo7RTosPk56RF+MTEZOYE8yS0ZHDRApDg8iHBYdQjYoNjQ/"),
        new("Exalted Orb", 38, 408, "UEZACAggloZmXlNKTkdCV0s7Oi8fZlk+WUoyMCcqLigfNCwdVUo1ODApBgUbJiUqNzEuJyQtBgQa"),
        new("Greater Exalted Orb", 102, 408, "TUQ+CggfloRmWE1FVU5EU0k4OjIhZlg8U0UzNC4rLCgdOC4hVUk4Uk5JCwgcLCotOTIvJyIrMS8+"),
        new("Perfect Exalted Orb", 165, 408, "U0c/Dwoel4VoXFBFU0tEVEo3OzAkZFc6WEcxNS4nLCgdNy0fWlVDV1BOEQocLSovOTQuNzQ6NTM+"),
        new("Chaos Orb", 38, 478, "em1ZPDU5aVk8ZllFKSQmOjInXU45Z1Y4TEE2FRIhOS8jVkoyY1E0KyUpAgUaIBsiNy0pLiglCAcc"),
        new("Greater Chaos Orb", 102, 478, "e2xYNTA3aFk7YVVDLiYoOjQoXlE4Y1I0Qzs0HhgiNy8jXU01XEsxSUZICAYdJCAhOC4qLycjMjM+"),
        new("Perfect Chaos Orb", 165, 478, "e2xYNTA3aFk7YVVDLiYoOjQoXlE4Y1I0Qzs0HhgiNy8jXU01XEsxSUZICAYdJCAhOC4qLycjMjM+"),
        new("Orb of Alchemy", 250, 197, "LSs4BAUeZVdCEhIjKygnUUg1dl5Ah2lCNC81IyIuODQuTj8rPy4cJB8lBwYdIiA0NTU5HRkfCgga"),
        new("Vaal Orb", 320, 197, "SSUqJQ0cuEw6u0Y7lUc6YxsSlTUknkAtnko5QxkhURQSShMMVRoTTRYcIxIoRBwfOhYeTCYnGAod"),
        new("Orb of Annulment", 390, 197, "Sk5gCQshUVdjKCtAW19ug42YmaGwlZ21Gx4zFRYpfYSVpa27VV16ERUoBQQbFhgtXWJzOj9QBAcd"),
        new("Orb of Chance", 250, 267, "X0g2Ix8uhnllQz07KxsXWzwij31mYVZLIBsmKxkXSDMklYx8WElBCQcbCQcaMCYmUkc6FBEfCQge"),
        new("Fracturing Orb", 320, 267, ""),
        new("Divine Orb", 390, 267, "OjU8CQccf3JqIyM1ODBEhHFwZVVDYFJOIh8tCAgedmVwbVxKWkpADgogCAcdGxcqS0A9GxYeCAgd"),
        new("Mirror of Kalandra", 285, 337, ""),
        new("Hinekora's Lock", 355, 337, ""),
        new("Lesser Jeweller's Orb", 475, 197, "Dw0gBQUfQTIlCggdKR4mZEcxdlk4KR0XFRUkEA0dHxgSGhELOi4qExMlBAQcCQcaEw4aDgseBAUd"),
        new("Greater Jeweller's Orb", 538, 197, "LyMgDgscYEkzJh0kNCowY0k9XUItWz5BPjpLJhsfKBwXKR0aPCgmHRwuFg8eKRobJBsaJxsnCAke"),
        new("Perfect Jeweller's Orb", 601, 197, ""),
        new("Artificer's Orb", 601, 267, "ExUXDAwZFBcSFBYVQkVManJnNzw1BwkGExMSDw8eRk1EDxEMFRYRFhYaHyApGx4iDg0WEBAbBwYc"),
        new("Arcanist's Etcher", 461, 358, "NDYyHx4hOz5AFhYbBAYdGRstJSkwCw0dBQcdDA8jLTFACQweBwcgBAYeJys/CQofBAceBAUeBAUd"),
        new("Armourer's Scrap", 531, 358, "BwYfBQQeNzQ5IB8sKyswJiIhNjIvQkBBJCQvKSctIh0eKScjMDExISIsCQgbFxYfGRYdCgkbBQUb"),
        new("Blacksmith's Whetstone", 601, 358, "Pjs9DgweU05KDwwfExAlW1dVYl5WIBsoBwccXVxlY2BcHx0lBwYbBgYca2puNDQ4BgYbBAYdBAYc"),
        new("Glassblower's Bauble", 531, 428, "Pz9MDAofODw1R0VMLklAO35sSmBLS1pJWllWJS1HWFl0P0hER2JCUGlRCwklQixQOCo7ND05JCsx"),
        new("Gemcutter's Prism", 601, 428, "Dw8hCAccOCwyCgodJR0nTTwpMDAkUUtLNjZEJiIpLS0jP1NPOExVPjM0DQsdJSIdTFdTNzlADgwe"),
        new("Scroll of Wisdom", 601, 520, "LygsHhQgSi8tLxkkBgQdSDo3Zkc6Fg0fQCApHRkoSTUrHhgmGw8dORkfNCwyCQcfBwceBgYdBgUc"),
        new("Transmutation Shard", 215, 612, "NlGCAwUcJ0uIDBArHCAwPV2FLU59IEJ6ChArKy06O0FIIDhWIzxkBwskBwceKy00GSAoGCE6AwYd"),
        new("Regal Shard", 285, 612, "HRwsKCUpfW1MNi4xCQwmKjRSNzpMVUo7ST87KjtnIi1JNDhPLSw2CgkcKDNeGCA/BgcgBQUeBQYd"),
        new("Chance Shard", 355, 612, "SkNFBwYfsKicPThFEQwfk3NSa1xEdWteHx4uKSArdWpYTEM3RT46Dg4kIRkmMSgqEw8aDQkfBgYe"),
        new("Artificer's Shard", 426, 612, "LjY8BwcbFhsWDQ0cDA4iNTo3FxsWGx4VDQ0eLDJAKzApICEYJykgBgccLzM6KCsoKispDw8eBQUd"),
    ];
    private static readonly (int X, int Y)[] Free = [.. from y in new[] { 689, 752 } from x in new[] { 130, 193, 257, 320, 383, 447, 510 } select (x, y)];

    private const int Side = 55, Parts = 5;
    private const double SameLook = 0.22; // measured: the same currency up to 0.15, another from 0.28
    private static readonly Rectangle Panel = new(0, 90, 690, 790);

    /// <summary>Is this on the stash, for a client of this size?</summary>
    public static bool IsOver(Point p, Size client)
    {
        var s = Geometry.Scale(client);
        return p.X >= 0 && p.X < 680 * s && p.Y > 90 * s && p.Y < 890 * s;
    }

    /// <summary>Everything in the tab, or null when this isn't the currency tab.</summary>
    public static IReadOnlyList<Stack>? Read(PixelImage image)
    {
        var s = image.Height / Geometry.ReferenceHeight;
        if (image.Width < Panel.Right * s) return null;
        // Without groups of tabs the panel may sit higher or lower.
        var likely = Enumerable.Range(-50, 101).Select(dy => (Dy: dy, Count: Places.Count(p => LooksFilled(image, s, p.X, p.Y + dy)))).Where(d => d.Count > 0).ToList();
        if (likely.Count == 0) return null;
        var most = likely.Max(d => d.Count);
        var near = likely.Where(d => d.Count >= most - 1).OrderBy(d => Math.Abs(d.Dy)).ToList();
        var flat = Flatten(image, s);
        var best = near.Select(d =>
        {
            var filled = Places.Where(p => p.Colours.Length > 0 && Filled(flat, p.X, p.Y + d.Dy)).Select(p => Difference(p.Colours, LookOf(flat, p.X, p.Y + d.Dy))).ToList();
            return (d.Dy, All: filled.Count, Same: filled.Count(f => f < SameLook), Apart: filled.Sum(f => Math.Min(f, 1)));
        }).Where(d => d.Same > 0 && d.Same >= d.All * 0.75).OrderByDescending(d => d.Same).ThenBy(d => d.Apart).FirstOrDefault();
        if (best.Same == 0) return null;
        var halves = Halves(image, s);
        RectangleF At(int x, int y) => new((float)(x * s), (float)((y + best.Dy) * s), (float)(Side * s), (float)(Side * s));
        return
        [
            .. Places.Where(p => Filled(flat, p.X, p.Y + best.Dy)).AsParallel().AsOrdered().Select(p =>
                p.Colours.Length > 0 && Difference(p.Colours, LookOf(flat, p.X, p.Y + best.Dy)) >= SameLook
                    ? new Stack("", 0, At(p.X, p.Y)) : new Stack(p.Name, Number(halves, p.X, p.Y + best.Dy), At(p.X, p.Y))),
            .. Free.Where(f => Filled(flat, f.X, f.Y + best.Dy)).Select(f => new Stack("", 0, At(f.X, f.Y))),
        ];
    }

    /// <summary>The blue the game puts behind an item, or the green of the one under the mouse.</summary>
    private static bool IsBack((int R, int G, int B) c) => c.R <= 14 && (c.G <= 14 && c.B is >= 17 and <= 42 || c.B <= 14 && c.G is >= 17 and <= 42);

    private static bool LooksFilled(PixelImage image, double s, int x, int y)
    {
        bool Back(int dx, int dy) => IsBack(image.Rgb(Math.Clamp((int)((x + dx + 0.5) * s), 0, image.Width - 1), Math.Clamp((int)((y + dy + 0.5) * s), 0, image.Height - 1)));
        // The corners are seldom under the art, and just outside there is a frame, unlike in any other tab.
        var inside = (Back(4, 4) ? 1 : 0) + (Back(50, 4) ? 1 : 0) + (Back(4, 50) ? 1 : 0) + (Back(50, 50) ? 1 : 0);
        return inside >= 3 && !Back(-4, 27) && !Back(59, 27) && !Back(27, -4) && !Back(27, 59);
    }

    private static bool Filled(PixelImage flat, int x, int y)
    {
        var back = 0;
        for (var j = 3; j < Side - 3; j++)
            for (var i = 3; i < Side - 3; i++)
                if (IsBack(flat.Rgb(x + i, y + j))) back++;
        return back > (Side - 6) * (Side - 6) * 0.1;
    }

    private static byte[] LookOf(PixelImage flat, int x, int y)
    {
        var look = new List<byte>();
        for (var row = 0; row < Parts; row++)
            for (var col = 0; col < Parts; col++)
            {
                if (row < 2 && col < 3) continue;
                int r = 0, g = 0, b = 0;
                for (var j = 0; j < 10; j++)
                    for (var i = 0; i < 10; i++)
                    {
                        var c = flat.Rgb(x + 2 + col * 10 + i, y + 2 + row * 10 + j);
                        (r, g, b) = (r + c.R, g + c.G, b + c.B);
                    }
                look.AddRange([(byte)(r / 100), (byte)(g / 100), (byte)(b / 100)]);
            }
        return [.. look];
    }

    private static double Difference(byte[] a, byte[] b)
    {
        double apart = 0, light = 1;
        for (var i = 0; i < a.Length; i++) (apart, light) = (apart + Math.Abs(a[i] - b[i]), light + a[i] + b[i]);
        return 2 * apart / light;
    }

    /// <summary>That, and the same half a pixel to the right, half a pixel down, and both: a thin 1 would blur away if the values between pixels were guessed.</summary>
    public static PixelImage[] Halves(PixelImage image, double s) => [Flatten(image, s), Flatten(image, s, 0.5), Flatten(image, s, 0, 0.5), Flatten(image, s, 0.5, 0.5)];

    /// <summary>The left of the picture as it would be 1125 pixels high, or a part of a pixel to the right and down in it.</summary>
    public static PixelImage Flatten(PixelImage image, double s, double right = 0, double lower = 0)
    {
        if (Math.Abs(s - 1) < 0.001 && right == 0 && lower == 0) return image;
        var (w, h) = (Math.Min(Panel.Right, (int)(image.Width / s)), (int)Geometry.ReferenceHeight);
        var (top, bottom) = (Panel.Top - 50, Panel.Bottom + 50);
        var (across, down) = (Weights(w, s, right), Weights(h, s, lower));
        // First along the rows, then down the columns. Bicubic, as averaging would blur the numbers.
        var from = Math.Max(0, down[top].From);
        var until = Math.Min(image.Height, down[bottom - 1].From + down[bottom - 1].Parts.Length);
        var rows = new float[until - from, w, 3];
        Parallel.For(from, until, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var (start, parts) = across[x];
                double r = 0, g = 0, b = 0;
                for (var i = 0; i < parts.Length; i++)
                {
                    var c = image.Rgb(Math.Clamp(start + i, 0, image.Width - 1), y);
                    (r, g, b) = (r + c.R * parts[i], g + c.G * parts[i], b + c.B * parts[i]);
                }
                (rows[y - from, x, 0], rows[y - from, x, 1], rows[y - from, x, 2]) = ((float)r, (float)g, (float)b);
            }
        });
        var pixels = new int[w * h];
        Parallel.For(top, bottom, y =>
        {
            var (start, parts) = down[y];
            for (var x = 0; x < w; x++)
            {
                double r = 0, g = 0, b = 0;
                for (var i = 0; i < parts.Length; i++)
                {
                    var at = Math.Clamp(start + i, from, until - 1) - from;
                    (r, g, b) = (r + rows[at, x, 0] * parts[i], g + rows[at, x, 1] * parts[i], b + rows[at, x, 2] * parts[i]);
                }
                static int Level(double v) => (int)Math.Clamp(v + 0.5, 0, 255);
                pixels[y * w + x] = Color.FromArgb(Level(r), Level(g), Level(b)).ToArgb();
            }
        });
        return new PixelImage(w, h, pixels);
    }

    /// <summary>For every pixel of the result, which ones of the original count and how much.</summary>
    private static (int From, double[] Parts)[] Weights(int count, double s, double over)
    {
        var wide = Math.Max(1, s);
        static double Cubic(double t) => (t = Math.Abs(t)) < 1 ? 1.5 * t * t * t - 2.5 * t * t + 1 : t < 2 ? -0.5 * t * t * t + 2.5 * t * t - 4 * t + 2 : 0;
        return [.. Enumerable.Range(0, count).Select(x =>
        {
            var centre = (x + 0.5 + over) * s - 0.5;
            var first = (int)Math.Ceiling(centre - 2 * wide);
            var parts = Enumerable.Range(first, (int)Math.Floor(centre + 2 * wide) - first + 1).Select(i => Cubic((i - centre) / wide)).ToArray();
            var sum = parts.Sum();
            return (first, parts.Select(p => p / sum).ToArray());
        })];
    }

    // The game's digits, 12 x 16 each, as how white every pixel is; averaged over many numbers.
    private const string Digits = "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";
    private static readonly int[] Widths = [10, 5, 8, 7, 8, 7, 8, 7, 9, 9];
    private static readonly double[][,] Shapes = [.. Enumerable.Range(0, 10).Select(Shape)];

    private static double[,] Shape(int digit)
    {
        var all = Convert.FromBase64String(Digits);
        var shape = new double[Widths[digit] + 2, 18]; // one pixel of nothing around it
        for (var y = 0; y < 16; y++) for (var x = 0; x < Widths[digit]; x++) shape[x + 1, y + 1] = all[digit * 192 + y * 12 + x] / 255.0;
        return shape;
    }

    // Measured at six sizes and four places between the pixels: a real digit scores 0.62 or more, and where a number ends the art gets 0.42
    // at most. Only a 1 can get as little as 0.39, being so thin. What lies between isn't certain.
    private const double Real = 0.57, Nothing = 0.5, ThinOne = 0.42, NoOne = 0.34;

    /// <summary>The stack size in a slot, or 0 when it can't be read for certain.</summary>
    public static int Number(PixelImage[] halves, int x, int y)
    {
        // The darkest of the three colours, in half pixels: only white is bright in all of them.
        const int W = 110, H = 56;
        var light = new double[W, H];
        for (var j = 0; j < H; j++)
            for (var i = 0; i < W; i++)
            {
                var flat = halves[i % 2 + j % 2 * 2];
                var (r, g, b) = flat.Rgb(Math.Clamp(x - 2 + i / 2, 0, flat.Width - 1), Math.Clamp(y - 2 + j / 2, 0, flat.Height - 1));
                light[i, j] = Math.Min(r, Math.Min(g, b));
            }

        // All in half pixels from here on, from the corner of the slot.
        double Score(int digit, int at, int top)
        {
            var shape = Shapes[digit];
            var (w, h) = (shape.GetLength(0), shape.GetLength(1));
            var (left, up) = (at + 4 - 2, top + 4 - 2);
            if (left < 0 || up < 0 || left + 2 * w > W || up + 2 * h > H) return 0;
            double a = 0, b = 0, aa = 0, bb = 0, ab = 0, on = 0;
            var (n, whites) = (w * h, 0);
            for (var i = 0; i < w; i++)
                for (var j = 0; j < h; j++)
                {
                    var (p, q) = (shape[i, j], light[left + 2 * i, up + 2 * j]);
                    (a, b, aa, bb, ab) = (a + p, b + q, aa + p * p, bb + q * q, ab + p * q);
                    if (p > 0.75) (on, whites) = (on + q, whites + 1);
                }
            var both = (aa - a * a / n) * (bb - b * b / n);
            return (both <= 0 ? 0 : (ab - a * b / n) / Math.Sqrt(both)) + (on / Math.Max(1, whites) - 200) / 400;
        }

        var first = (from digit in Enumerable.Range(0, 10) from at in Enumerable.Range(4, 13) from top in Enumerable.Range(0, 13) select (Score: Score(digit, at, top), Digit: digit, At: at, Top: top))
            .GroupBy(f => f.Digit).Select(g => g.MaxBy(f => f.Score)).OrderByDescending(f => f.Score).ToList();
        if (first[0].Score < Real || first[0].Score - first[1].Score < 0.04 || first[0].Digit == 0) return 0;
        var (number, end) = (first[0].Digit, first[0].At + 2 * Widths[first[0].Digit]);
        for (var digits = 1; digits < 6; digits++)
        {
            var next = (from digit in Enumerable.Range(0, 10) from gap in Enumerable.Range(-5, 11) from top in Enumerable.Range(first[0].Top - 1, 3) select (Score: Score(digit, end + gap, top), Digit: digit, At: end + gap))
                .GroupBy(f => f.Digit).Select(g => g.MaxBy(f => f.Score)).OrderByDescending(f => f.Score).ToList();
            var (score, ahead, one) = (next[0].Score, next[0].Score - next[1].Score, next[0].Digit == 1);
            if (score < (one ? NoOne : Nothing)) return number;
            if (!(score >= Real && ahead >= 0.05 || one && score >= ThinOne && ahead >= 0.13)) return 0;
            (number, end) = (number * 10 + next[0].Digit, next[0].At + 2 * Widths[next[0].Digit]);
        }
        return 0;
    }
}
