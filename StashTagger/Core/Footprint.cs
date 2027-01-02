namespace StashTagger.Core;

/// <summary>Works out which cells the item under the cursor covers.</summary>
public static class Footprint
{
    private static readonly Size S11 = new(1, 1), S21 = new(2, 1), S13 = new(1, 3), S14 = new(1, 4),
        S22 = new(2, 2), S23 = new(2, 3), S24 = new(2, 4), S12 = new(1, 2);

    private static readonly Dictionary<string, Size[]> Sizes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Rings"] = [S11], ["Amulets"] = [S11], ["Jewels"] = [S11], ["Charms"] = [S11],
        ["Stackable Currency"] = [S11], ["Waystones"] = [S11], ["Tablet"] = [S11], ["Expedition Logbooks"] = [S11], ["Belts"] = [S21],
        ["Life Flasks"] = [S12], ["Mana Flasks"] = [S12],
        ["Helmets"] = [S22], ["Gloves"] = [S22], ["Boots"] = [S22], ["Body Armours"] = [S23],
        ["Quivers"] = [S23], ["Bucklers"] = [S22], ["Foci"] = [S23], ["Shields"] = [S23, S24],
        ["Wands"] = [S13, S23], ["Sceptres"] = [S23], ["Bows"] = [S24], ["Crossbows"] = [S24],
        ["Staves"] = [S14], ["Quarterstaves"] = [S24], ["Spears"] = [S14], ["Flails"] = [S23],
        ["One Hand Maces"] = [S23], ["Two Hand Maces"] = [S24], ["One Hand Swords"] = [S23],
        ["Two Hand Swords"] = [S24], ["One Hand Axes"] = [S23], ["Two Hand Axes"] = [S24],
        ["Daggers"] = [S13], ["Claws"] = [S22], ["Traps"] = [S22], ["Trap Tools"] = [S22], ["Fishing Rods"] = [S14], ["Talismans"] = [S22],
    };

    private static readonly string[] NotGear = ["Stackable Currency", "Waystones", "Tablet", "Expedition Logbooks"];

    /// <summary>Item types a filter can be for, as the game writes them.</summary>
    public static IReadOnlyList<string> Gear { get; } = Sizes.Keys.Except(NotGear).Concat(["Relics", "Waystones", "Tablet", "Expedition Logbooks"]).Order().ToList();

    /// <summary>The best guess at an item's size from its text alone.</summary>
    public static Size SizeOf(string itemClass, string itemName) =>
        SizesFor(itemClass) is { Count: > 1 } several ? ItemSizes.Find(itemName) ?? several[0] : SizesFor(itemClass)[0];

    private static readonly Size[] Common = [S11, S12, S21, S13, S14, S22, S23, S24];

    public static IReadOnlyList<Size> SizesFor(string? itemClass) =>
        itemClass != null && Sizes.TryGetValue(itemClass, out var s) ? s : Common;

    /// <summary>
    /// The footprint in cells. Without a scan (or when the scan shows nothing there) this is the
    /// placement best centred on the cursor, which is also how hidden cells are guessed. Returns null if every placement collides with a tag.
    /// </summary>
    public static Rectangle? Choose(Grid grid, GridScan? scan, Point cell, string? itemClass,
        IReadOnlyCollection<Rectangle> taken, PointF? cursor = null, string? itemName = null) => Choose(grid, scan, cell, itemClass, taken, cursor, itemName, out _);

    /// <param name="sure">The picture settles it; otherwise this is only the likeliest of several places.</param>
    public static Rectangle? Choose(Grid grid, GridScan? scan, Point cell, string? itemClass,
        IReadOnlyCollection<Rectangle> taken, PointF? cursor, string? itemName, out bool sure)
    {
        sure = false;
        var at = cursor ?? new PointF(cell.X + 0.5f, cell.Y + 0.5f);
        // Quad cells hold the same item in the same number of cells as normal ones.
        // Only a class with several sizes needs the name.
        var sizes = SizesFor(itemClass);
        if (itemClass != null && Sizes.ContainsKey(itemClass) && sizes.Count > 1 && ItemSizes.Find(itemName) is { } exact) sizes = [exact];
        if (scan != null && scan.Cells[cell.X, cell.Y] != CellClass.Empty)
        {
            // Every highlighted slot belongs to the pointed-at item, even if a popup hides some of the others.
            var lit = Highlighted(scan, cell);
            // One slot in five may be filled by art so dark that no green shows.
            if (lit is { } l && sizes.Contains(l.Size) && CellsIn(scan, l).Count(c => c == CellClass.Hover) * 5 >= l.Width * l.Height * 4) { sure = true; return l; }
            // Dark green art next door can look like a little more of the highlight.
            if (lit != null && Placements(grid, cell, sizes, []).Where(p => Lit(scan, p)).ToList() is [var only]
                && (CellsIn(scan, lit.Value).Count(c => c == CellClass.Hover) - only.Width * only.Height) * 3 <= only.Width * only.Height)
            {
                sure = true;
                return only;
            }
            bool Fits(Rectangle p) => SameItem(scan, p) && (lit is not { } h || p.Contains(h));
            var possible = Placements(grid, cell, sizes, taken).Where(Fits).ToList();
            // Nothing fits around the existing tags: one of them is wrong, so ignore them rather than use empty slots.
            if (possible.Count == 0) possible = Placements(grid, cell, sizes, []).Where(Fits).ToList();
            if (possible.Count == 0 && scan.Cells[cell.X, cell.Y] == CellClass.Hidden)
            {
                lit = null; // the green next to this covered slot is a neighbour's
                possible = Placements(grid, cell, sizes, taken).Where(Fits).ToList();
            }
            if (possible.Count == 0 && lit != null) return null; // this text is some other item's
            sure = possible.Count == 1;
            var visible = possible.Where(p => !scan.Covered || !Touches(scan, p, CellClass.Hidden)).ToList();
            // Borders can't be trusted under a popup, so unless a fully visible placement has clean borders,
            // go by the cursor: people point near the middle of an item.
            // But not where a neighbour can be seen running across the border: what shows of it is still sure.
            if (visible.Count < possible.Count && !visible.Any(p => Borders(scan, p).Crossed < 0.1 && SeenGaps(scan, p) == 0))
                return possible.OrderBy(p => Borders(scan, p).Crossed >= 0.2 ? 1 : 0).ThenBy(p => SeenGaps(scan, p))
                    .ThenBy(p => OffCentre(p, at)).ThenByDescending(p => p.Width * p.Height).First();
            bool Tidy(Rectangle p) => Borders(scan, p).Crossed < 0.1 && SeenGaps(scan, p) == 0;
            sure |= visible.Count(Tidy) == 1 && !possible.Except(visible).Any(p => Borders(scan, p).Crossed < 0.2);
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
    public static Rectangle? Highlighted(GridScan scan, Point cell)
    {
        // The slot itself can be out of sight, under the word of a label or filled by art, with the green around it.
        if (scan.Cells[cell.X, cell.Y] is not (CellClass.Hover or CellClass.Hidden)) return null;
        // Only what hangs together with it: green art elsewhere is something else.
        var lit = new List<Point> { cell };
        for (var i = 0; i < lit.Count; i++)
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new Point(lit[i].X + dx, lit[i].Y + dy) is { X: >= 0, Y: >= 0 } p && p.X < scan.Grid.Cols && p.Y < scan.Grid.Rows
                    && scan.Cells[p.X, p.Y] == CellClass.Hover && !lit.Contains(p)) lit.Add(p);
        if (lit.Count == 1 && scan.Cells[cell.X, cell.Y] == CellClass.Hidden) return null;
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

    /// <summary>The whole highlight is in view, with nothing beside it that could be hiding more of it.</summary>
    public static bool Outlined(GridScan scan, Rectangle r) =>
        CellsIn(scan, r).All(c => c == CellClass.Hover)
        && !Beside(scan, r).Contains(CellClass.Hidden);

    private static IEnumerable<CellClass> Beside(GridScan scan, Rectangle r) =>
        from c in Enumerable.Range(r.Left - 1, r.Width + 2) from y in Enumerable.Range(r.Top - 1, r.Height + 2)
        where c >= 0 && y >= 0 && c < scan.Grid.Cols && y < scan.Grid.Rows && !r.Contains(c, y) && (c >= r.Left && c < r.Right || y >= r.Top && y < r.Bottom)
        select scan.Cells[c, y];

    public static bool Lit(GridScan scan, Rectangle r) => CellsIn(scan, r).All(c => c == CellClass.Hover);

    /// <summary>Nothing in the picture speaks against an item being exactly here: no empty slot, no slot of another item, no green running on outside.</summary>
    public static bool StillRight(GridScan scan, Rectangle r) =>
        SameItem(scan, r) && !(Touches(scan, r, CellClass.Hover) && Beside(scan, r).Contains(CellClass.Hover));

    /// <summary>Partly over empty slots for certain. A dark popup can look empty too, but never without hiding something close by.</summary>
    public static bool OnNothing(GridScan scan, Rectangle r) =>
        OnEmpty(scan, r) && !Touches(scan, r, CellClass.Hidden) && !Beside(scan, r).Contains(CellClass.Hidden);

    public static bool OnEmpty(GridScan scan, Rectangle r) => Touches(scan, r, CellClass.Empty);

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

    /// <summary>Lines inside it that are in full view with nothing crossing them, as between two items.</summary>
    private static int SeenGaps(GridScan scan, Rectangle r)
    {
        bool Open(int c, int y) => scan.Cells[c, y] != CellClass.Hidden;
        var rows = Enumerable.Range(r.Top, r.Height).ToArray();
        var cols = Enumerable.Range(r.Left, r.Width).ToArray();
        return Enumerable.Range(r.Left + 1, r.Width - 1).Count(line => rows.All(y => Open(line - 1, y) && Open(line, y) && scan.VerticalEdges[line, y] < Clean))
               + Enumerable.Range(r.Top + 1, r.Height - 1).Count(line => cols.All(x => Open(x, line - 1) && Open(x, line) && scan.HorizontalEdges[x, line] < Clean));
    }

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
