namespace StashTagger.Core;

/// <summary>Hidden: neither an item background nor an empty slot, so something (usually a popup) is over it.</summary>
/// Hover: the green the game paints under the item being pointed at.
public enum CellClass { Empty, Normal, Red, Hidden, Hover }

/// <summary>What one scan keeps of a grid: a class per cell and how much art crosses each cell edge.</summary>
public sealed class GridScan(Grid grid, CellClass[,] cells, double[,] verticalEdges, double[,] horizontalEdges, bool[,]? red = null)
{
    public Grid Grid { get; } = grid;
    public CellClass[,] Cells { get; } = cells;                   // [col, row]
    /// <summary>Red slots, remembered even while the game's green highlight covers them.</summary>
    public bool[,] Red { get; } = red ?? RedCells(cells);
    /// <summary>What each slot in use looks like; only for the inventory.</summary>
    public byte[]?[,]? Prints { get; init; }
    /// <summary>Slots with a stack size on them; only for the inventory.</summary>
    public StackSign[,]? Stacks { get; init; }
    public double[,] VerticalEdges { get; } = verticalEdges;      // [line, row], line 0..Cols
    public double[,] HorizontalEdges { get; } = horizontalEdges;  // [col, line], line 0..Rows
    private static bool[,] RedCells(CellClass[,] cells)
    {
        var red = new bool[cells.GetLength(0), cells.GetLength(1)];
        for (var c = 0; c < red.GetLength(0); c++)
            for (var r = 0; r < red.GetLength(1); r++) red[c, r] = cells[c, r] == CellClass.Red;
        return red;
    }

    /// <summary>This scan with some areas unknown, because our own labels were over them.</summary>
    public GridScan Without(IEnumerable<Rectangle> areas)
    {
        var cells = (CellClass[,])Cells.Clone();
        var red = (bool[,])Red.Clone();
        foreach (var a in areas)
            for (var c = Math.Max(0, a.Left); c < Math.Min(Grid.Cols, a.Right); c++)
                for (var r = Math.Max(0, a.Top); r < Math.Min(Grid.Rows, a.Bottom); r++)
                    (cells[c, r], red[c, r]) = (CellClass.Hidden, false);
        return new GridScan(Grid, cells, VerticalEdges, HorizontalEdges, red) { Prints = Prints, Stacks = Stacks };
    }

    /// <summary>This scan with everything a later picture of the same grid shows; what that one hides is kept from this one.</summary>
    /// <param name="moved">Items may have been moved since: what the later picture hides is then unknown, not as it was.</param>
    public GridScan Merge(GridScan later, bool moved = false)
    {
        int cols = Grid.Cols, rows = Grid.Rows;
        bool Shows(GridScan s, int c, int r) => c < 0 || r < 0 || c >= cols || r >= rows || s.Cells[c, r] != CellClass.Hidden;
        // An edge is only measured properly when both its slots are in view. With one of them under a popup or a label
        // in each picture, what was measured is the popup: nothing is known, and that must not count as art crossing it.
        double Edge(double[,] now, double[,] before, int i, int j, Point a, Point b) =>
            Shows(later, a.X, a.Y) && Shows(later, b.X, b.Y) ? now[i, j] : !moved && Shows(this, a.X, a.Y) && Shows(this, b.X, b.Y) ? before[i, j] : 0;
        bool Lit(int c, int r)
        {
            for (var x = Math.Max(0, c - 1); x <= Math.Min(cols - 1, c + 1); x++)
                for (var y = Math.Max(0, r - 3); y <= Math.Min(rows - 1, r + 3); y++)
                    if (later.Cells[x, y] == CellClass.Hover) return true;
            return false;
        }
        var cells = new CellClass[cols, rows];
        var red = new bool[cols, rows];
        for (var c = 0; c < cols; c++)
            for (var r = 0; r < rows; r++)
            {
                // The old highlight has moved on; only the later picture's counts.
                cells[c, r] = moved || later.Cells[c, r] != CellClass.Hidden ? later.Cells[c, r]
                    // Out of sight beside the item being pointed at: it may be part of it, so it mustn't count as another's.
                    : Cells[c, r] != CellClass.Empty && Lit(c, r) ? CellClass.Hidden
                    : Cells[c, r] == CellClass.Hover ? (Red[c, r] ? CellClass.Red : CellClass.Normal) : Cells[c, r];
                red[c, r] = later.Cells[c, r] is CellClass.Hidden or CellClass.Hover ? Red[c, r] : later.Red[c, r];
            }
        var vertical = new double[cols + 1, rows];
        var horizontal = new double[cols, rows + 1];
        for (var k = 0; k <= cols; k++)
            for (var r = 0; r < rows; r++)
                vertical[k, r] = Edge(later.VerticalEdges, VerticalEdges, k, r, new(k - 1, r), new(k, r));
        for (var c = 0; c < cols; c++)
            for (var k = 0; k <= rows; k++)
                horizontal[c, k] = Edge(later.HorizontalEdges, HorizontalEdges, c, k, new(c, k - 1), new(c, k));
        // In use, but with one of our labels over the icon.
        bool Unseen(int c, int r) => later.Cells[c, r] == CellClass.Hidden || later.Cells[c, r] != CellClass.Empty && later.Prints?[c, r] == null;
        var prints = Prints == null || later.Prints == null ? later.Prints ?? Prints : new byte[]?[cols, rows];
        if (Prints != null && later.Prints != null)
            for (var c = 0; c < cols; c++)
                for (var r = 0; r < rows; r++) prints![c, r] = Unseen(c, r) ? Prints[c, r] : later.Prints[c, r];
        var stacks = later.Stacks ?? Stacks;
        if (Stacks != null && later.Stacks != null)
        {
            stacks = new StackSign[cols, rows];
            for (var c = 0; c < cols; c++)
                for (var r = 0; r < rows; r++) stacks[c, r] = Unseen(c, r) ? Stacks[c, r] : later.Stacks[c, r];
        }
        return new GridScan(Grid, cells, vertical, horizontal, red) { Prints = prints, Stacks = stacks };
    }

    /// <summary>Could an item at this cell be partly hidden? Items are at most 2 wide and 4 high.</summary>
    public bool HiddenNear(Point cell)
    {
        for (var c = Math.Max(0, cell.X - 1); c <= Math.Min(Grid.Cols - 1, cell.X + 1); c++)
            for (var r = Math.Max(0, cell.Y - 3); r <= Math.Min(Grid.Rows - 1, cell.Y + 3); r++)
                if (Cells[c, r] == CellClass.Hidden) return true;
        return false;
    }

    public int Occupied => Cells.Cast<CellClass>().Count(c => c is CellClass.Normal or CellClass.Red or CellClass.Hover);
    public int Hidden => Cells.Cast<CellClass>().Count(c => c == CellClass.Hidden);

    /// <summary>Enough hidden cells for a popup; a few alone are just art filling its cells. Quad cells are a quarter the area.</summary>
    public bool Covered => Hidden >= (Grid.Kind == GridKind.Quad ? 24 : 6);
}

public static class ScanAnalyzer
{
    public static IReadOnlyList<GridScan> Scan(PixelImage image, DetectionOptions? options = null, Point? at = null) =>
        GridDetector.Detect(image, options, at).Select(g => Analyze(image, g)).ToList();

    public static GridScan Analyze(PixelImage image, Grid grid)
    {
        var scale = image.Height / Geometry.ReferenceHeight;
        var margin = Math.Max(2, (int)Math.Round(3 * scale));
        var cells = new CellClass[grid.Cols, grid.Rows];
        for (var c = 0; c < grid.Cols; c++)
            for (var r = 0; r < grid.Rows; r++)
            {
                var cell = grid.CellRect(c, r);
                cells[c, r] = Classify(image, cell, margin, grid.Kind == GridKind.Quad ? 0.04 : 0.12);
                if (cells[c, r] == CellClass.Hidden && grid.Kind != GridKind.Quad && FullOfArt(image, cell, margin)) cells[c, r] = CellClass.Normal;
            }

        var vertical = new double[grid.Cols + 1, grid.Rows];
        var horizontal = new double[grid.Cols, grid.Rows + 1];
        // The outside of the grid is always a border, so those edges stay at zero.
        for (var k = 1; k < grid.Cols; k++)
            for (var r = 0; r < grid.Rows; r++)
                vertical[k, r] = Crossing(image, grid.X + k * grid.Pitch, grid.Y + r * grid.Pitch, grid.Pitch, margin, true);
        for (var c = 0; c < grid.Cols; c++)
            for (var k = 1; k < grid.Rows; k++)
                horizontal[c, k] = Crossing(image, grid.Y + k * grid.Pitch, grid.X + c * grid.Pitch, grid.Pitch, margin, false);
        byte[]?[,]? prints = null;
        StackSign[,]? stacks = null;
        if (grid.Kind == GridKind.Inventory)
        {
            prints = new byte[]?[grid.Cols, grid.Rows];
            stacks = new StackSign[grid.Cols, grid.Rows];
            for (var c = 0; c < grid.Cols; c++)
                for (var r = 0; r < grid.Rows; r++)
                    if (cells[c, r] is CellClass.Normal or CellClass.Hover && AllKnown(image, grid.CellRect(c, r), margin)) (prints[c, r], stacks[c, r]) = (IconPrint.Take(image, grid.CellRect(c, r)), StackNumber.Numeral(image, grid.CellRect(c, r)) ? StackSign.Gem : StackNumber.Has(image, grid.CellRect(c, r)) ? StackSign.Number : StackSign.None);
        }
        return new GridScan(grid, cells, vertical, horizontal) { Prints = prints, Stacks = stacks };
    }

    /// <summary>
    /// A stack or gem whose glow leaves none of the slot's background to see, such as some runes. A popup over the slot is mostly
    /// dark: one with a 1 in just that place lit 29% of it, and the rune 90% (57% greyed out).
    /// </summary>
    private static bool FullOfArt(PixelImage image, RectangleF cell, int margin)
    {
        int lit = 0, total = 0;
        var least = StackNumber.Dimmed(image, cell) ? 36 : 60; // greyed out it has 0.6 of the light
        for (var y = Math.Max(0, (int)cell.Top + margin); y < Math.Min(image.Height, (int)cell.Bottom - margin); y++)
            for (var x = Math.Max(0, (int)cell.Left + margin); x < Math.Min(image.Width, (int)cell.Right - margin); x++, total++)
            {
                if (!image.Known(x, y)) return false;
                var (r, g, b) = image.Rgb(x, y);
                if (Math.Max(r, Math.Max(g, b)) > least) lit++;
            }
        return lit > total * 0.5 && (StackNumber.Has(image, cell) || StackNumber.Numeral(image, cell));
    }

    private static bool AllKnown(PixelImage image, RectangleF cell, int margin)
    {
        for (var y = Math.Max(0, (int)cell.Top + margin); y < Math.Min(image.Height, (int)cell.Bottom - margin); y += 2)
            for (var x = Math.Max(0, (int)cell.Left + margin); x < Math.Min(image.Width, (int)cell.Right - margin); x += 2)
                if (!image.Known(x, y)) return false;
        return true;
    }

    private static bool IsBlue(int r, int g, int b) => r <= 12 && g <= 12 && b is >= 19 and <= 40;
    private static bool IsGreen(int r, int g, int b) => r <= 12 && b <= 12 && g is >= 19 and <= 40;
    private static bool IsRed(int r, int g, int b) => r is >= 30 and <= 55 && g <= 13 && b <= 13;

    /// <param name="least">Share of background that proves an item. Popup text alone can reach about 0.11, but art
    /// fills small quad cells more, so those need a lower bar.</param>
    private static CellClass Classify(PixelImage image, RectangleF cell, int margin, double least)
    {
        int blue = 0, red = 0, green = 0, paint = 0, bright = 0, total = 0;
        double light = 0;
        for (var y = Math.Max(0, (int)cell.Top + margin); y < Math.Min(image.Height, (int)cell.Bottom - margin); y++)
            for (var x = Math.Max(0, (int)cell.Left + margin); x < Math.Min(image.Width, (int)cell.Right - margin); x++)
            {
                if (!image.Known(x, y)) continue;
                var (r, g, b) = image.Rgb(x, y);
                if (IsBlue(r, g, b)) blue++;
                else if (IsRed(r, g, b)) red++;
                else if (IsGreen(r, g, b))
                {
                    green++;
                    if (Highlight.IsPaint(r, g, b)) paint++; // the very shade of the highlight, give or take
                }
                var l = (r + g + b) / 3.0;
                light += l;
                if (l > 16) bright++;
                total++;
            }
        if (total == 0) return CellClass.Hidden;
        // Nothing else has this green, popups least of all, so a little of it is enough even where art fills the slot.
        if (paint >= total * 0.03 && green > blue + red) return CellClass.Hover;
        // An empty slot is an even, very dark grey (about 6 on average, never bright).
        if (blue + red < total * least)
            return light / total is >= 3.5 and <= 10 && bright < total * 0.03 ? CellClass.Empty : CellClass.Hidden;
        return red > blue ? CellClass.Red : CellClass.Normal;
    }

    /// <summary>
    /// Share of an edge with art on both sides of the line, that is art running across it. Art that merely
    /// comes close on one side belongs to one item and says nothing about the border.
    /// </summary>
    private static double Crossing(PixelImage image, double line, double from, double length, int margin, bool vertical)
    {
        bool Art(int across, int along)
        {
            var (x, y) = vertical ? (across, along) : (along, across);
            if (x < 0 || y < 0 || x >= image.Width || y >= image.Height || !image.Known(x, y)) return false;
            var (r, g, b) = image.Rgb(x, y);
            return !IsBlue(r, g, b) && !IsRed(r, g, b) && !IsGreen(r, g, b);
        }

        int crossed = 0, total = 0;
        var centre = (int)Math.Round(line - 0.5);
        for (var along = (int)from + margin; along < (int)(from + length) - margin; along++, total++)
            if (Art(centre - margin, along) && Art(centre + margin, along)) crossed++;
        return total == 0 ? 0 : crossed / (double)total;
    }
}
