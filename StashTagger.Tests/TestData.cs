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
    public static List<Item> Truth => JsonSerializer.Deserialize<List<Item>>(Text("truth.json"), JsonFiles.Options)!;
    public static PixelImage Image(string name) => PixelImage.Load(PathOf(name));
}
