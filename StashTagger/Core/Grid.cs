namespace StashTagger.Core;

/// <summary>Window: any other grid of items, such as ritual rewards, expedition dealers and merchants.</summary>
public enum GridKind { Stash, Quad, Inventory, Window }

public enum StashMode { Auto, Normal, Quad }

/// <summary>An item grid on the game client area, in client pixels.</summary>
public sealed record Grid(GridKind Kind, double X, double Y, double Pitch, double Confidence = 0, bool Detected = false)
{
    /// <summary>The size of a window's grid; the others always have the same one.</summary>
    public Size Slots { get; init; }
    public int Cols => Kind switch { GridKind.Window => Slots.Width, GridKind.Quad => 24, _ => 12 };
    public int Rows => Kind switch { GridKind.Window => Slots.Height, GridKind.Quad => 24, GridKind.Stash => 12, _ => 5 };
    public double Width => Cols * Pitch;
    public double Height => Rows * Pitch;
    public RectangleF Bounds => new((float)X, (float)Y, (float)Width, (float)Height);

    public Point? CellAt(Point p)
    {
        var col = (int)Math.Floor((p.X - X) / Pitch);
        var row = (int)Math.Floor((p.Y - Y) / Pitch);
        return col >= 0 && row >= 0 && col < Cols && row < Rows ? new Point(col, row) : null;
    }

    /// <summary>The same slots on screen, though a window's grid may have been seen to reach less far this time.</summary>
    public bool SameAs(Grid other)
    {
        if (Kind != other.Kind) return false;
        double dx = X - other.X, dy = Y - other.Y;
        if (Kind == GridKind.Window)
        {
            if (Math.Abs(Pitch - other.Pitch) > Pitch / 50 || !Bounds.IntersectsWith(other.Bounds)) return false;
            (dx, dy) = (dx - Math.Round(dx / Pitch) * Pitch, dy - Math.Round(dy / Pitch) * Pitch);
        }
        return Math.Abs(dx) < Pitch / 8 && Math.Abs(dy) < Pitch / 8;
    }

    /// <summary>A point in cell units: (2.5, 0.5) is the middle of the third cell.</summary>
    public PointF InCells(Point p) => new((float)((p.X - X) / Pitch), (float)((p.Y - Y) / Pitch));

    public RectangleF CellRect(int col, int row, int w = 1, int h = 1) =>
        new((float)(X + col * Pitch), (float)(Y + row * Pitch), (float)(w * Pitch), (float)(h * Pitch));
}

/// <summary>
/// Default positions. The UI scales with client height; the stash hangs off the left edge and the
/// inventory off the right one. Units are for a 1125 pixel high client.
/// </summary>
public static class Geometry
{
    public const double ReferenceHeight = 1125;
    public const double StashPitch = 54.68, InventoryPitch = 54.83;
    public const double StashX = 17.9, StashY = 168.6;
    public const double InventoryFromRight = 675.2, InventoryY = 615.1;

    public static double Scale(Size client) => client.Height / ReferenceHeight;

    public static double Pitch(GridKind kind, Size client) => Scale(client) * kind switch
    {
        GridKind.Stash => StashPitch,
        GridKind.Quad => StashPitch / 2,
        _ => InventoryPitch,
    };

    public static Grid Default(GridKind kind, Size client)
    {
        var s = Scale(client);
        return kind == GridKind.Inventory
            ? new Grid(kind, client.Width - InventoryFromRight * s, InventoryY * s, Pitch(kind, client))
            : new Grid(kind, StashX * s, StashY * s, Pitch(kind, client));
    }

    public static IReadOnlyList<Grid> Defaults(Size client, StashMode mode) =>
    [
        Default(mode == StashMode.Quad ? GridKind.Quad : GridKind.Stash, client),
        Default(GridKind.Inventory, client),
    ];
}
