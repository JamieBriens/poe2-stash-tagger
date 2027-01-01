namespace StashTagger.Core;

/// <summary>Works out which cells the item under the cursor covers.</summary>
public static class Footprint
{
    private static readonly Size S11 = new(1, 1), S21 = new(2, 1), S13 = new(1, 3), S14 = new(1, 4),
        S22 = new(2, 2), S23 = new(2, 3), S24 = new(2, 4), S12 = new(1, 2);

    private static readonly Dictionary<string, Size[]> Sizes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Rings"] = [S11], ["Amulets"] = [S11], ["Jewels"] = [S11], ["Charms"] = [S11],
        ["Stackable Currency"] = [S11], ["Waystones"] = [S11], ["Belts"] = [S21],
        ["Life Flasks"] = [S12], ["Mana Flasks"] = [S12],
        ["Helmets"] = [S22], ["Gloves"] = [S22], ["Boots"] = [S22], ["Body Armours"] = [S23],
        ["Quivers"] = [S23], ["Bucklers"] = [S22], ["Foci"] = [S23], ["Shields"] = [S23, S24],
        ["Wands"] = [S13, S23], ["Sceptres"] = [S23], ["Bows"] = [S24], ["Crossbows"] = [S24],
        ["Staves"] = [S14], ["Quarterstaves"] = [S24], ["Spears"] = [S14], ["Flails"] = [S23],
        ["One Hand Maces"] = [S23], ["Two Hand Maces"] = [S24], ["One Hand Swords"] = [S23],
        ["Two Hand Swords"] = [S24], ["One Hand Axes"] = [S23], ["Two Hand Axes"] = [S24],
        ["Daggers"] = [S13], ["Claws"] = [S22], ["Traps"] = [S22], ["Trap Tools"] = [S22], ["Fishing Rods"] = [S14], ["Talismans"] = [S22],
    };

    private static readonly string[] NotGear = ["Stackable Currency", "Waystones"];

    /// <summary>Item types a filter can be for, as the game writes them.</summary>
    public static IReadOnlyList<string> Gear { get; } = Sizes.Keys.Except(NotGear).Append("Relics").Order().ToList();

    private static readonly Size[] Common = [S11, S12, S21, S13, S14, S22, S23, S24];

    public static IReadOnlyList<Size> SizesFor(string? itemClass) =>
        itemClass != null && Sizes.TryGetValue(itemClass, out var s) ? s : Common;

    /// <summary>
    /// The footprint in cells. Without a scan (or when the scan shows nothing there) this is the
    /// placement best centred on the cursor, which is also how hidden cells are guessed. Returns null if every placement collides with a tag.
    /// </summary>
    public static Rectangle? Choose(Grid grid, GridScan? scan, Point cell, string? itemClass,
        IReadOnlyCollection<Rectangle> taken, PointF? cursor = null, string? itemName = null)
    {
        var at = cursor ?? new PointF(cell.X + 0.5f, cell.Y + 0.5f);
        // Quad cells hold the same item in the same number of cells as normal ones.
        // Only a class with several sizes needs the name.
        var sizes = SizesFor(itemClass);
        if (itemClass != null && Sizes.ContainsKey(itemClass) && sizes.Count > 1 && ItemSizes.Find(itemName) is { } exact) sizes = [exact];
        if (scan != null && scan.Cells[cell.X, cell.Y] != CellClass.Empty)
        {
            // Every highlighted slot belongs to the pointed-at item, even if a popup hides some of the others.
            var lit = Highlighted(scan, cell);
            if (lit is { } l && sizes.Contains(l.Size) && CellsIn(scan, l).All(c => c == CellClass.Hover)) return l;
            bool Fits(Rectangle p) => SameItem(scan, p) && (lit is not { } h || p.Contains(h));
            var possible = Placements(grid, cell, sizes, taken).Where(Fits).ToList();
            // Nothing fits around the existing tags: one of them is wrong, so ignore them rather than use empty slots.
            if (possible.Count == 0) possible = Placements(grid, cell, sizes, []).Where(Fits).ToList();
            if (possible.Count == 0 && lit != null) return null; // this text is some other item's
            var visible = possible.Where(p => !scan.Covered || !Touches(scan, p, CellClass.Hidden)).ToList();
            // Borders can't be trusted under a popup, so unless a fully visible placement has clean borders,
            // go by the cursor: people point near the middle of an item.
            if (visible.Count < possible.Count && !visible.Any(p => Borders(scan, p).Crossed < 0.1))
                return possible.OrderBy(p => OffCentre(p, at)).ThenByDescending(p => p.Width * p.Height).First();
            var best = visible
                .Select(p => (Rect: p, Score: Borders(scan, p)))
                // Stray popup text can cross a border a little, so with a popup up the small differences mean nothing.
                .OrderBy(x => scan.Covered && x.Score.Crossed < 0.1 ? 0 : x.Score.Crossed)
                .ThenBy(x => scan.Covered ? 0 : x.Score.Separators)
                .ThenBy(x => OffCentre(x.Rect, at)).ThenByDescending(x => x.Rect.Width * x.Rect.Height)
                .Select(x => (Rectangle?)x.Rect)
                .FirstOrDefault();
            if (best != null) return best;
        }
        // Neither the picture nor the type says how big it is: better no box than a one-slot guess.
        if (scan != null && itemClass != null && !Sizes.ContainsKey(itemClass)) return null;
        return Placements(grid, cell, sizes, taken)
            .OrderBy(p => Array.IndexOf(sizes.ToArray(), p.Size)).ThenBy(p => OffCentre(p, at))
            .Select(p => (Rectangle?)p)
            .FirstOrDefault();
    }

    /// <summary>The box around the game's own highlight, which is the item's exact footprint when all of it is visible.</summary>
    private static Rectangle? Highlighted(GridScan scan, Point cell)
    {
        if (scan.Cells[cell.X, cell.Y] != CellClass.Hover) return null;
        var lit = (from c in Enumerable.Range(0, scan.Grid.Cols) from r in Enumerable.Range(0, scan.Grid.Rows)
                   where scan.Cells[c, r] == CellClass.Hover select new Point(c, r)).ToList();
        int x = lit.Min(p => p.X), y = lit.Min(p => p.Y);
        return new Rectangle(x, y, lit.Max(p => p.X) - x + 1, lit.Max(p => p.Y) - y + 1);
    }

    private static IEnumerable<Rectangle> Placements(Grid grid, Point cell, IReadOnlyList<Size> sizes, IReadOnlyCollection<Rectangle> taken)
    {
        foreach (var size in sizes)
            for (var x = cell.X - size.Width + 1; x <= cell.X; x++)
                for (var y = cell.Y - size.Height + 1; y <= cell.Y; y++)
                {
                    var r = new Rectangle(x, y, size.Width, size.Height);
                    if (x >= 0 && y >= 0 && r.Right <= grid.Cols && r.Bottom <= grid.Rows && !taken.Any(r.IntersectsWith))
                        yield return r;
                }
    }

    private static IEnumerable<CellClass> CellsIn(GridScan scan, Rectangle r) =>
        from c in Enumerable.Range(r.Left, r.Width) from y in Enumerable.Range(r.Top, r.Height) select scan.Cells[c, y];

    /// <summary>No empty cells, and every visible cell has the same background.</summary>
    private static bool SameItem(GridScan scan, Rectangle r) =>
        CellsIn(scan, r).Where(c => c != CellClass.Hidden).Distinct().ToList() is var seen
        && !seen.Contains(CellClass.Empty) && seen.Count <= 1;

    private static bool Touches(GridScan scan, Rectangle r, CellClass kind) => CellsIn(scan, r).Contains(kind);

    private static double OffCentre(Rectangle r, PointF at)
    {
        double dx = r.X + r.Width / 2.0 - at.X, dy = r.Y + r.Height / 2.0 - at.Y;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// False when art clearly runs across this border: right borders measure under 0.2, wrong ones mostly over 1.
    /// That means the text belongs to a different item than the one under the cursor.
    /// </summary>
    public static bool Plausible(GridScan scan, Rectangle r) =>
        Touches(scan, r, CellClass.Hidden) || Touches(scan, r, CellClass.Empty) || Borders(scan, r).Crossed < 0.6;

    private const double Clean = 0.012; // under about one pixel of an edge

    /// <summary>
    /// Art never crosses an item's own border, so the less art crosses a placement's border the better.
    /// Among equals, an inner grid line that nothing crosses anywhere suggests two items, not one.
    /// </summary>
    private static (double Crossed, int Separators) Borders(GridScan scan, Rectangle r)
    {
        // What crosses into a covered slot is the popup, not art, and nothing crosses into an empty one.
        bool Covered(int c, int y) => c >= 0 && y >= 0 && c < scan.Grid.Cols && y < scan.Grid.Rows
                                      && (scan.Cells[c, y] == CellClass.Empty || scan.Covered && scan.Cells[c, y] == CellClass.Hidden);
        double Vertical(int line, int row) => Covered(line - 1, row) || Covered(line, row) || scan.VerticalEdges[line, row] < Clean ? 0 : scan.VerticalEdges[line, row];
        double Horizontal(int col, int line) => Covered(col, line - 1) || Covered(col, line) || scan.HorizontalEdges[col, line] < Clean ? 0 : scan.HorizontalEdges[col, line];
        var rows = Enumerable.Range(r.Top, r.Height).ToArray();
        var cols = Enumerable.Range(r.Left, r.Width).ToArray();

        var crossed = rows.Sum(y => Vertical(r.Left, y) + Vertical(r.Right, y))
                      + cols.Sum(x => Horizontal(x, r.Top) + Horizontal(x, r.Bottom));
        var separators = Enumerable.Range(r.Left + 1, r.Width - 1).Count(line => rows.All(y => Vertical(line, y) == 0))
                         + Enumerable.Range(r.Top + 1, r.Height - 1).Count(line => cols.All(x => Horizontal(x, line) == 0));
        return (Math.Round(crossed, 3), separators);
    }
}
