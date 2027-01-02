namespace StashTagger.Core;

public sealed record DetectionOptions(StashMode Mode = StashMode.Auto, Point StashOffset = default, Point InventoryOffset = default);

/// <summary>Finds item grids in one picture from the periodicity of their lines.</summary>
public static class GridDetector
{
    private const double Accept = 0.40;      // mean share of each line that is visible
    private const double SomeEvidence = 0.15; // at the default position: unclear rather than absent
    private const double WeakLine = 0.15;

    /// <param name="at">Where the mouse is: if that isn't on the stash or inventory, a grid of any size is looked for around it.</param>
    public static IReadOnlyList<Grid> Detect(PixelImage image, DetectionOptions? options = null, Point? at = null)
    {
        options ??= new DetectionOptions();
        var size = new Size(image.Width, image.Height);
        var s = Geometry.Scale(size);
        var maps = LineMap.Build(image, 0, 1, Math.Max(2, (int)Math.Round(3 * s)));
        var (exact, near, wide) = (maps[0], maps[1], maps[2]);
        var result = new List<Grid>();

        var stash = options.Mode switch
        {
            StashMode.Normal => Find(exact, near, wide, GridKind.Stash, size, null),
            StashMode.Quad => Find(exact, near, wide, GridKind.Quad, size, null),
            _ => FindEither(exact, near, wide, size),
        };
        // The bottom of the inventory with the panel above it can pass for a stash when a popup hides the rest.
        var pack = Geometry.Default(GridKind.Inventory, size);
        if (stash != null && Overlaps(stash.Bounds, pack.Bounds, pack.Pitch) && Steps(stash, pack) != null) stash = null;
        var stashKind = options.Mode == StashMode.Quad ? GridKind.Quad : GridKind.Stash;
        stash ??= Fallback(near, wide, Geometry.Default(stashKind, size));
        if (stash != null) result.Add(Offset(stash, options.StashOffset));

        var taken = stash?.Bounds;
        var inventory = Find(exact, near, wide, GridKind.Inventory, size, taken)
                        ?? Fallback(near, wide, pack);
        if (inventory != null) inventory = Settle(inventory, pack);
        if (inventory != null) result.Add(Offset(inventory, options.InventoryOffset));

        if (at is { } p) result.AddRange(Windows(exact, near, wide, size, result, [p]));
        return result;
    }

    /// <summary>The same as giving Detect each of these points in turn, for the one price.</summary>
    public static IReadOnlyList<Grid> Windows(PixelImage image, IReadOnlyList<Grid> others, IEnumerable<Point> points)
    {
        var size = new Size(image.Width, image.Height);
        var maps = LineMap.Build(image, 0, 1, Math.Max(2, (int)Math.Round(3 * Geometry.Scale(size))));
        return Windows(maps[0], maps[1], maps[2], size, others, points);
    }

    private static List<Grid> Windows(LineMap exact, LineMap near, LineMap wide, Size size, IReadOnlyList<Grid> others, IEnumerable<Point> points)
    {
        var edge = (float)(30 * Geometry.Scale(size));
        var taken = others.Where(g => g.Detected).Select(g => g.Bounds).ToList();
        return points.Where(p => !taken.Any(t => RectangleF.Inflate(t, edge, edge).Contains(p)))
            .Select(p => Around(exact, near, wide, p, Geometry.Pitch(GridKind.Stash, size), taken)).OfType<Grid>().ToList();
    }

    private const int Reach = 2; // slots each way that are looked at around the mouse
    private const double WindowAccept = 0.45; // real slots measure 0.36 to 0.89, nearly all over 0.47

    /// <summary>A grid of unknown extent, from the lines around the mouse. Every window uses the stash's slot size.</summary>
    private static Grid? Around(LineMap exact, LineMap near, LineMap wide, Point at, double pitch, IReadOnlyList<RectangleF> taken)
    {
        var (score, x, y) = Phase(near, at, pitch, taken);
        if (score < WindowAccept) return null;
        var cell = new Grid(GridKind.Window, x, y, pitch) { Slots = new Size(1, 1) };
        var area = Grow(near, wide, cell, new Rectangle(0, 0, 1, 1), taken);
        if (area.Width * area.Height < 4) return null;
        var rough = new Grid(GridKind.Window, x + area.X * pitch, y + area.Y * pitch, pitch) { Slots = area.Size };
        return Refine(exact, rough) with { Confidence = score, Detected = true };
    }

    /// <summary>Where the lines fall, for one slot size. The score is how complete the clearest part of the slot borders around the mouse are.</summary>
    private static (double Score, double X, double Y) Phase(LineMap near, Point at, double pitch, IReadOnlyList<RectangleF> taken)
    {
        const int across = 2 * Reach + 1;
        var best = (Score: 0.0, X: 0.0, Y: 0.0);
        var sides = new double[2 * across * (across + 1)];
        var off = new double[sides.Length]; // the same, but through the middle of the slots: busy art has lines there too
        var half = (int)Math.Round(pitch / 2);
        var margin = (int)Math.Max(1, pitch / 14); // the corners belong to both lines
        // Lines of a grid that is known already say nothing about another one beside it.
        bool Known(double lx, double ly) => taken.Any(t => lx > t.Left - margin && lx < t.Right + margin && ly > t.Top - margin && ly < t.Bottom + margin);
        for (var px = 0; px < (int)Math.Ceiling(pitch); px++)
            for (var py = 0; py < (int)Math.Ceiling(pitch); py++)
            {
                double left = at.X - px - Reach * pitch, top = at.Y - py - Reach * pitch;
                var n = 0;
                for (var line = 0; line <= across; line++)
                    for (var k = 0; k < across; k++)
                    {
                        int fromY = (int)Math.Round(top + k * pitch) + margin, toY = (int)Math.Round(top + (k + 1) * pitch) - margin;
                        int fromX = (int)Math.Round(left + k * pitch) + margin, toX = (int)Math.Round(left + (k + 1) * pitch) - margin;
                        var (v, h) = ((int)Math.Round(left + line * pitch), (int)Math.Round(top + line * pitch));
                        if (Known(v, (fromY + toY) / 2)) (off[n], sides[n++]) = (0, 0);
                        else
                        {
                        off[n] = near.Vertical(v + half, fromY, toY) / (double)(toY - fromY);
                        sides[n++] = near.Vertical(v, fromY, toY) / (double)(toY - fromY);
                        }
                        if (Known((fromX + toX) / 2, h)) (off[n], sides[n++]) = (0, 0);
                        else
                        {
                        off[n] = near.Horizontal(h + half, fromX, toX) / (double)(toX - fromX);
                        sides[n++] = near.Horizontal(h, fromX, toX) / (double)(toX - fromX);
                        }
                    }
                // In the corner of a window only 9 of the 25 slots looked at are part of it, and those have 24 sides.
                Array.Sort(sides, off);
                var score = 0.0;
                for (var k = sides.Length - 24; k < sides.Length; k++) score += (sides[k] - off[k]) / 24;
                if (score > best.Score) best = (score, left + Reach * pitch, top + Reach * pitch);
            }
        return best;
    }

    /// <summary>Adds rows and columns for as long as they have visible lines; one hidden row or column doesn't end it.</summary>
    private static Rectangle Grow(LineMap near, LineMap wide, Grid cell, Rectangle area, IReadOnlyList<RectangleF> taken)
    {
        // How much of the far side and the lines between its slots a further row or column shows.
        double Shown(Rectangle strip, bool column, int farLine)
        {
            var r = cell.CellRect(strip.X, strip.Y, strip.Width, strip.Height);
            if (taken.Any(t => Overlaps(t, r, cell.Pitch))) return 0;
            int x0 = (int)r.Left, x1 = (int)r.Right, y0 = (int)r.Top, y1 = (int)r.Bottom;
            var far = column ? wide.Vertical((int)Math.Round(cell.X + farLine * cell.Pitch), y0, y1) / (double)(y1 - y0)
                : wide.Horizontal((int)Math.Round(cell.Y + farLine * cell.Pitch), x0, x1) / (double)(x1 - x0);
            var between = Enumerable.Range(0, (column ? strip.Height : strip.Width) + 1).Select(k => column
                ? near.Horizontal((int)Math.Round(cell.Y + (strip.Y + k) * cell.Pitch), x0, x1) / (double)(x1 - x0)
                : near.Vertical((int)Math.Round(cell.X + (strip.X + k) * cell.Pitch), y0, y1) / (double)(y1 - y0))
                .OrderDescending().Take((column ? strip.Height : strip.Width) / 2 + 1).Average(); // the frame around a window has another look
            return (far + between) / 2;
        }

        bool grew;
        do
        {
            grew = false;
            for (var step = 1; step <= 2; step++)
            {
                if (area.Width + step <= 24)
                {
                    if (Shown(new Rectangle(area.Right + step - 1, area.Y, 1, area.Height), true, area.Right + step) >= 0.3) { area.Width += step; grew = true; }
                    else if (Shown(new Rectangle(area.X - step, area.Y, 1, area.Height), true, area.X - step) >= 0.3) { area.X -= step; area.Width += step; grew = true; }
                }
                if (area.Height + step <= 24)
                {
                    if (Shown(new Rectangle(area.X, area.Bottom + step - 1, area.Width, 1), false, area.Bottom + step) >= 0.3) { area.Height += step; grew = true; }
                    else if (Shown(new Rectangle(area.X, area.Y - step, area.Width, 1), false, area.Y - step) >= 0.3) { area.Y -= step; area.Height += step; grew = true; }
                }
                if (grew) break;
            }
        } while (grew);
        return area;
    }

    /// <summary>
    /// A normal grid's lines are every second line of a quad grid, so look for the normal pattern first and
    /// then whether there are lines half way across its cells. Falls back to a full quad search.
    /// </summary>
    private static Grid? FindEither(LineMap exact, LineMap near, LineMap wide, Size size)
    {
        var normal = Find(exact, near, wide, GridKind.Stash, size, null);
        if (normal == null) return Find(exact, near, wide, GridKind.Quad, size, null);

        Grid? quad = null;
        foreach (var dx in (ReadOnlySpan<int>)[0, -1, 1])
            foreach (var dy in (ReadOnlySpan<int>)[0, -1, 1])
            {
                var half = normal.Pitch / 2;
                var candidate = Refine(exact, new Grid(GridKind.Quad, normal.X - 0.5 + dx * half, normal.Y - 0.5 + dy * half, half));
                var (confidence, weak) = Measure(near, wide, candidate);
                if (confidence >= Accept && weak <= AllowedWeak(GridKind.Quad) && confidence > (quad?.Confidence ?? 0))
                    quad = candidate with { Confidence = confidence, Detected = true };
            }
        return quad ?? normal;
    }

    /// <summary>How many whole slots lie between two grids on the same lines, or null if they aren't.</summary>
    private static Point? Steps(Grid g, Grid from)
    {
        double dx = (g.X - from.X) / g.Pitch, dy = (g.Y - from.Y) / g.Pitch;
        var steps = new Point((int)Math.Round(dx), (int)Math.Round(dy));
        return Math.Abs(dx - steps.X) < 0.04 && Math.Abs(dy - steps.Y) < 0.04 ? steps : null;
    }

    /// <summary>
    /// With its first rows under a popup the inventory looks the same a few slots further down. It never really
    /// moves by whole slots, so such a find is put back where it belongs.
    /// </summary>
    private static Grid Settle(Grid g, Grid home) =>
        Steps(g, home) is { } by && Math.Abs(by.X) < home.Cols && Math.Abs(by.Y) < home.Rows
            ? g with { X = g.X - by.X * g.Pitch, Y = g.Y - by.Y * g.Pitch } : g;

    private static int AllowedWeak(GridKind kind) => kind == GridKind.Quad ? 4 : 2;

    private static Grid Offset(Grid g, Point by) => g with { X = g.X + by.X, Y = g.Y + by.Y };

    private static Grid? Fallback(LineMap near, LineMap wide, Grid def)
    {
        var (score, _) = Measure(near, wide, def);
        return score >= SomeEvidence ? def with { Confidence = score } : null;
    }

    private static Grid? Find(LineMap exact, LineMap near, LineMap wide, GridKind kind, Size size, RectangleF? exclude)
    {
        var def = Geometry.Default(kind, size);
        var pitch = def.Pitch;
        int cols = def.Cols, rows = def.Rows;
        var offX = Enumerable.Range(0, cols + 1).Select(k => (int)Math.Round(k * pitch)).ToArray();
        var offY = Enumerable.Range(0, rows + 1).Select(k => (int)Math.Round(k * pitch)).ToArray();
        int gw = offX[cols], gh = offY[rows], w = near.Width, h = near.Height;
        const int slack = 4;
        if (gw > w + 2 * slack || gh > h + 2 * slack) return null;

        var best = (Score: double.MinValue, X: 0, Y: 0);
        var gate = new object();
        Parallel.For(-slack, h - gh + slack + 1,
            () => (Best: (Score: double.MinValue, X: 0, Y: 0), Col: new int[w], ColWide: new int[w], Row: new int[w + 1], RowWide: new int[w + 1]),
            (y, _, local) =>
            {
                var (_, col, colWide, row, rowWide) = local;
                for (var x = 0; x < w; x++)
                {
                    col[x] = near.Vertical(x, y, y + gh);
                    colWide[x] = wide.Vertical(x, y, y + gh);
                }
                Array.Clear(row);
                Array.Clear(rowWide);
                for (var k = 1; k < rows; k++) near.AddRow(y + offY[k], row);
                wide.AddRow(y, rowWide);
                wide.AddRow(y + gh, rowWide);

                for (var x = -slack; x <= w - gw + slack; x++)
                {
                    int x0 = Math.Clamp(x, 0, w), x1 = Math.Clamp(x + gw, 0, w);
                    var v = 0;
                    for (var k = 1; k < cols; k++) v += col[Math.Clamp(x + offX[k], 0, w - 1)];
                    v += colWide[Math.Clamp(x, 0, w - 1)] + colWide[Math.Clamp(x + gw, 0, w - 1)];
                    var hor = row[x1] - row[x0] + rowWide[x1] - rowWide[x0];
                    var score = (v / (double)gh + hor / (double)gw) / (cols + rows + 2)
                                - 0.01 * Math.Min(1, (Math.Abs(x - def.X) + Math.Abs(y - def.Y)) / h);
                    if (score <= local.Best.Score) continue;
                    if (exclude is { } e && Overlaps(e, new RectangleF(x, y, gw, gh), pitch)) continue;
                    local.Best = (score, x, y);
                }
                return local;
            },
            local =>
            {
                lock (gate)
                    if (local.Best.Score > best.Score
                        || (local.Best.Score == best.Score && (local.Best.Y, local.Best.X).CompareTo((best.Y, best.X)) < 0))
                        best = local.Best;
            });

        if (best.Score < Accept * 0.8) return null;
        var grid = Refine(exact, def with { X = best.X, Y = best.Y });
        var (confidence, weak) = Measure(near, wide, grid);
        return confidence >= Accept && weak <= AllowedWeak(kind) ? grid with { Confidence = confidence, Detected = true } : null;
    }

    private static bool Overlaps(RectangleF a, RectangleF b, double pitch)
    {
        var i = RectangleF.Intersect(a, b);
        return i.Width > pitch / 2 && i.Height > pitch / 2;
    }

    /// <summary>Mean visible share of all lines, and how many inner lines are all but missing.</summary>
    private static (double Score, int Weak) Measure(LineMap near, LineMap wide, Grid g)
    {
        int x0 = (int)Math.Round(g.X), y0 = (int)Math.Round(g.Y);
        int x1 = (int)Math.Round(g.X + g.Width), y1 = (int)Math.Round(g.Y + g.Height);
        double sum = 0;
        var weak = 0;
        for (var k = 0; k <= g.Cols; k++)
        {
            var inner = k > 0 && k < g.Cols;
            var share = (inner ? near : wide).Vertical((int)Math.Round(g.X + k * g.Pitch), y0, y1) / (double)(y1 - y0);
            sum += share;
            if (inner && share < WeakLine) weak++;
        }
        for (var k = 0; k <= g.Rows; k++)
        {
            var inner = k > 0 && k < g.Rows;
            var share = (inner ? near : wide).Horizontal((int)Math.Round(g.Y + k * g.Pitch), x0, x1) / (double)(x1 - x0);
            sum += share;
            if (inner && share < WeakLine) weak++;
        }
        return (sum / (g.Cols + g.Rows + 2), weak);
    }

    /// <summary>
    /// Sub-pixel position and exact pitch: finds the centre of every inner line near the rough match and
    /// fits origin + k * pitch through them. Returned coordinates are pixel edges (line pixel + 0.5).
    /// </summary>
    private static Grid Refine(LineMap exact, Grid rough)
    {
        int x0 = (int)rough.X, y0 = (int)rough.Y, x1 = (int)(rough.X + rough.Width), y1 = (int)(rough.Y + rough.Height);
        var across = Centres(rough.X, rough.Pitch, rough.Cols, at => exact.Vertical(at, y0, y1));
        var down = Centres(rough.Y, rough.Pitch, rough.Rows, at => exact.Horizontal(at, x0, x1));

        // Common slope, separate origins; lines far off the first fit (art edges) are left out of the second.
        var pitch = rough.Pitch;
        for (var pass = 0; pass < 2; pass++)
        {
            var originX = Origin(across, pitch, rough.X);
            var originY = Origin(down, pitch, rough.Y);
            double top = 0, bottom = 0;
            foreach (var (set, origin) in new[] { (across, originX), (down, originY) })
            {
                var used = set.Where(c => Math.Abs(c.At - origin - c.K * pitch) <= 2).ToList();
                if (used.Count < 2) continue;
                var mk = used.Average(c => c.K);
                var ma = used.Average(c => c.At);
                top += used.Sum(c => c.Weight * (c.K - mk) * (c.At - ma));
                bottom += used.Sum(c => c.Weight * (c.K - mk) * (c.K - mk));
            }
            if (bottom > 0) pitch = Math.Clamp(top / bottom, rough.Pitch * 0.995, rough.Pitch * 1.005);
        }
        return rough with { X = Origin(across, pitch, rough.X) + 0.5, Y = Origin(down, pitch, rough.Y) + 0.5, Pitch = pitch };
    }

    private static List<(int K, double At, double Weight)> Centres(double start, double pitch, int lines, Func<int, int> coverage)
    {
        var result = new List<(int, double, double)>();
        for (var k = 1; k < lines; k++)
        {
            var guess = (int)Math.Round(start + k * pitch);
            var peak = Enumerable.Range(guess - 3, 7).MaxBy(coverage);
            double weight = 0, sum = 0;
            for (var at = peak - 1; at <= peak + 1; at++)
            {
                weight += coverage(at);
                sum += coverage(at) * at;
            }
            if (weight > 0) result.Add((k, sum / weight, coverage(peak)));
        }
        return result;
    }

    /// <summary>Median of what each line says the origin is.</summary>
    private static double Origin(List<(int K, double At, double Weight)> lines, double pitch, double fallback)
    {
        if (lines.Count == 0) return fallback;
        var all = lines.Select(c => c.At - c.K * pitch).Order().ToList();
        return (all[(all.Count - 1) / 2] + all[all.Count / 2]) / 2;
    }
}
