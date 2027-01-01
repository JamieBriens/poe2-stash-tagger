namespace StashTagger.Tests;

internal static class GridAssert
{
    public static void At(IReadOnlyList<Grid> grids, GridKind kind, double x, double y)
    {
        var grid = Assert.Single(grids, g => g.Kind == kind);
        Assert.True(grid.Detected, $"{kind} was not detected");
        var tolerance = Math.Max(3, grid.Pitch * 0.06);
        Assert.Equal(x, grid.X, tolerance);
        Assert.Equal(y, grid.Y, tolerance);
    }
}
