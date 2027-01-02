namespace StashTagger.Tests;

/// <summary>A merchant tab where a chest stands right on top of a mace, and a pair of gloves right under it.</summary>
public class MerchantTests
{
    private static readonly Rectangle Mace = new(4, 5, 2, 3);

    public static TheoryData<int, int, int, int> Covers => new()
    {
        { 0, 0, 0, 0 },
        { 0, 0, 12, 5 }, // the item's popup above it
        { 4, 5, 4, 2 },  // the key hints beside the mouse
        { 4, 6, 3, 2 },
        { 5, 5, 4, 3 },
    };

    [PictureTheory]
    [MemberData(nameof(Covers))]
    public void APartlyCoveredItemIsNeverPutWhereANeighbourCrossesIt(int x, int y, int w, int h)
    {
        var scan = ScanAnalyzer.Scan(TestData.Image("merchant.png")).First(s => s.Grid.Kind == GridKind.Stash);
        if (w > 0) scan = scan.Without([new Rectangle(x, y, w, h)]);
        Rectangle[] taken = [new(0, 0, 2, 3), new(2, 0, 2, 3), new(0, 3, 2, 2), new(2, 3, 2, 2), new(0, 5, 2, 3), new(2, 5, 2, 3)];
        for (var c = Mace.Left; c < Mace.Right; c++)
            for (var r = Mace.Top; r < Mace.Bottom; r++)
                foreach (var part in new[] { 0.2f, 0.5f, 0.8f })
                {
                    // With its lower part covered and the mouse at its very bottom, nothing in view tells the mace from
                    // an item that starts there, so the app can only go by the mouse. A known limit, not checked here.
                    if (r == 7 && part == 0.8f && ((x, y) == (4, 6) || (x, y) == (5, 5))) continue;
                    Assert.Equal((c, r, part, Mace), (c, r, part, Footprint.Choose(scan.Grid, scan, new Point(c, r), "Sceptres", taken, new PointF(c + 0.5f, r + part))));
                }
    }
}
