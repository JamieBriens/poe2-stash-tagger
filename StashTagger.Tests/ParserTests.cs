namespace StashTagger.Tests;

public class ParserTests
{
    [Fact]
    public void FixtureA()
    {
        var item = ItemParser.Parse(TestData.Text("fixtureA.txt"))!;
        Assert.Equal("Body Armours", item.ItemClass);
        Assert.Equal("Rare", item.Rarity);
        Assert.Equal("Viper Sanctuary", item.Name);
        Assert.Equal("Death Mantle", item.Base);
        Assert.Equal(75, item.ItemLevel);
        Assert.Equal("Level 75, 67 Str, 67 Int", item.Requirements);
        Assert.Equal("459 (augmented)", item.Properties["Armour"]);
        Assert.Equal("128 (augmented)", item.Properties["Energy Shield"]);
        Assert.Equal(6, item.Mods.Count);
        Assert.True(item.AffixTypesKnown);
        Assert.Equal(3, item.Affixes(ModKind.Prefix));
        Assert.Equal(2, item.Affixes(ModKind.Suffix));

        var life = item.Mods.Single(m => m.Text == "+219 to maximum Life");
        Assert.Equal((ModKind.Prefix, 2, "Rapturous"), (life.Kind, life.Tier, life.AffixName));
        Assert.Equal([219], life.Values);
        Assert.Equal([new RollRange(200, 224)], life.Ranges);

        var thorns = item.Mods.Single(m => m.Text == "55 to 61 Physical Thorns damage");
        Assert.Equal([55, 61], thorns.Values);
        Assert.Equal([new RollRange(40, 60), new RollRange(61, 92)], thorns.Ranges);
        Assert.Equal(ModKind.Implicit, item.Mods[0].Kind);
        Assert.False(item.Corrupted || item.Unidentified || item.Mirrored);
    }

    [Fact]
    public void FixtureB()
    {
        var item = ItemParser.Parse(TestData.Text("fixtureB.txt"))!;
        Assert.Equal(("Quivers", "Magic", "Gleaming Volant Quiver of Vanquishing"), (item.ItemClass, item.Rarity, item.Name));
        Assert.Equal("Level 60", item.Requirements);
        Assert.Contains(item.Mods, m => m.Text == "Adds 5 to 11 Physical Damage to Attacks" && m.Kind == ModKind.Prefix && m.Tier == 5);
        Assert.Contains(item.Mods, m => m.Text == "25% increased Arrow Speed" && m.Kind == ModKind.Implicit);
        Assert.Contains(item.Mods, m => m.Text == "Gain 35 Life per enemy killed" && m.Kind == ModKind.Suffix);
    }

    [Fact]
    public void PlainCopy()
    {
        var item = ItemParser.Parse("""
            Item Class: Boots
            Rarity: Rare
            Storm Span
            Iron Greaves
            --------
            Quality: +20% (augmented)
            Armour: 200 (augmented)
            --------
            Requirements:
            Level: 60
            --------
            Sockets: S S
            --------
            Item Level: 70
            --------
            +10% to Fire Resistance (rune)
            --------
            30% increased Movement Speed
            +120 to maximum Life
            --------
            Corrupted
            """)!;
        Assert.Equal("Iron Greaves", item.Base);
        Assert.Equal("S S", item.Properties["Sockets"]);
        Assert.True(item.Corrupted);
        Assert.False(item.AffixTypesKnown);
        Assert.Equal(ModKind.Rune, item.Mods[0].Kind);
        Assert.Equal(["+10% to Fire Resistance", "30% increased Movement Speed", "+120 to maximum Life"], item.Mods.Select(m => m.Text));
    }

    [Fact]
    public void AdvancedModCanSpanLines()
    {
        var item = ItemParser.Parse("Item Class: Rings\nRarity: Rare\nA\nB\n--------\nItem Level: 1\n--------\n{ Prefix Modifier \"x\" (Tier: 1) }\n+10 to Spirit\n5% increased Rarity of Items found\n")!;
        Assert.Equal(2, item.Mods.Count);
        Assert.All(item.Mods, m => Assert.Equal(ModKind.Prefix, m.Kind));
        Assert.Equal(1, item.Affixes(ModKind.Prefix));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData(null)]
    public void NotAnItem(string? text) => Assert.Null(ItemParser.Parse(text));

    [Theory]
    [InlineData("Item Class:\nRarity:\n--------\n{ }\n(((\n:::\n-------- junk (1-")]
    [InlineData("Rarity: Rare\n{ Prefix Modifier (Tier: 99999999999999999999) }\n+((1-2)) to")]
    public void GarbageDoesNotThrow(string text) => ItemParser.Parse(text);
}
