using System.Text.Json;

namespace StashTagger.Tests;

internal static class TestData
{
    public sealed record Item(int Col, int Row, int W, int H, string Class, bool Red)
    {
        public Rectangle Rect => new(Col, Row, W, H);
    }

    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Data", name);
    public static string Text(string name) => File.ReadAllText(PathOf(name));
    public static FilterSet Filters => FilterStore.BuiltIn();
    /// <summary>Without the filters that go by the affix score, so that the first example is one to disenchant.</summary>
    public static FilterSet Plain
    {
        get
        {
            var set = Filters;
            set.Filters.RemoveAll(f => f.StatGroups.Any(g => g.Stats.Any(s => s.Stat == AffixScore.Name)));
            return set;
        }
    }
    public static List<Item> Truth => JsonSerializer.Deserialize<List<Item>>(Text("truth.json"), JsonFiles.Options)!;
    public static PixelImage Image(string name) => PixelImage.Load(PathOf(name));
}
