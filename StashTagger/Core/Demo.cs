using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json;

namespace StashTagger.Core;

/// <summary>Offline run on a saved picture: no hooks, no input, no screen or clipboard reads.</summary>
public static class Demo
{
    public sealed record Cursor(GridKind Grid, int Col, int Row, string Class, Verdict Verdict);

    public static void Run(string input, string output, string cursorsFile)
    {
        var cursors = JsonSerializer.Deserialize<List<Cursor>>(File.ReadAllText(cursorsFile), JsonFiles.Options) ?? [];
        var image = PixelImage.Load(input);
        var watch = Stopwatch.StartNew();
        var scans = ScanAnalyzer.Scan(image);
        var elapsed = watch.ElapsedMilliseconds;

        var tags = new List<DrawnTag>();
        var taken = scans.ToDictionary(s => s, _ => new List<Rectangle>());
        foreach (var c in cursors)
        {
            var scan = scans.FirstOrDefault(s => s.Grid.Kind == c.Grid);
            if (scan == null || c.Col < 0 || c.Row < 0 || c.Col >= scan.Grid.Cols || c.Row >= scan.Grid.Rows) continue;
            if (Footprint.Choose(scan.Grid, scan, new Point(c.Col, c.Row), c.Class, taken[scan]) is not { } r) continue;
            taken[scan].Add(r);
            tags.Add(new DrawnTag(scan.Grid.CellRect(r.X, r.Y, r.Width, r.Height), c.Verdict,
                scan.Cells[c.Col, c.Row] == CellClass.Red));
        }

        var stash = scans.FirstOrDefault(s => s.Grid.Kind != GridKind.Inventory)?.Grid;
        var status = $"Demo: {scans.Sum(s => s.Occupied)} slots in use, scan {elapsed} ms";
        var at = stash == null ? PointF.Empty : new PointF((float)stash.X, (float)(stash.Y + stash.Height + 8));
        using var overlay = OverlayRenderer.Render(new Scene(new Size(image.Width, image.Height), tags, status, at));
        using var result = new Bitmap(input);
        result.SetResolution(overlay.HorizontalResolution, overlay.VerticalResolution);
        using var canvas = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.DrawImage(result, new Rectangle(Point.Empty, canvas.Size));
            g.DrawImage(overlay, new Rectangle(Point.Empty, canvas.Size));
        }
        canvas.Save(output, ImageFormat.Png);

        Console.WriteLine($"scan {elapsed} ms, {tags.Count} tags");
        foreach (var s in scans)
            Console.WriteLine($"{s.Grid.Kind} x={s.Grid.X:0.0} y={s.Grid.Y:0.0} pitch={s.Grid.Pitch:0.00} " +
                              $"confidence={s.Grid.Confidence:0.00} detected={s.Grid.Detected}");
    }
}
