using System.Windows.Threading;
using StashTagger.UI;

namespace StashTagger.Tests;

public sealed class FilterStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("stashtagger-test-").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void WhatToCraftOnGoesForEverySetAndIsKept()
    {
        var store = new FilterStore(_folder);
        Assert.All(store.Sets, s => Assert.Equal(CraftLimit.Magic, s.CraftUpTo)); // without ever choosing
        store.CraftOn(CraftLimit.Normal);
        var mine = store.Duplicate(store.Active);
        Assert.Equal(CraftLimit.Normal, mine.CraftUpTo);
        Assert.DoesNotContain("craftUpTo", mine.ToJson(), StringComparison.OrdinalIgnoreCase); // not shared with the set
        store = new FilterStore(_folder);
        Assert.Equal(3, store.Sets.Count);
        Assert.All(store.Sets, s => Assert.Equal(CraftLimit.Normal, s.CraftUpTo));
        foreach (var broken in new[] { "", "7", "often" })
        {
            File.WriteAllText(Path.Combine(_folder, "craft.txt"), broken);
            Assert.Equal(CraftLimit.Magic, new FilterStore(_folder).CraftUpTo);
        }
    }

    [Fact]
    public void ACopyIsKeptAndStaysActive()
    {
        var store = new FilterStore(_folder);
        Assert.True(store.Active.BuiltIn);
        var mine = store.Duplicate(store.Active);
        mine.Filters[0].Name = "Changed";
        store.Save(mine);
        store.Use(mine);
        store.Rename(mine, "Mine: <v1>");

        var again = new FilterStore(_folder);
        Assert.Equal(("Mine: <v1>", false, "Changed"), (again.Active.Name, again.Active.BuiltIn, again.Active.Filters[0].Name));
        Assert.Equal("Great boots", again.Sets[0].Filters[0].Name); // the built-in one is untouched
        again.Delete(again.Active);
        Assert.True(again.Active.BuiltIn);
        Assert.Equal(2, new FilterStore(_folder).Sets.Count);
    }

    [Fact]
    public void ExportedSetsImportAsNewOnes()
    {
        var store = new FilterStore(_folder);
        var mine = store.Duplicate(store.Active);
        var shared = Path.Combine(_folder, "elsewhere.txt");
        File.WriteAllText(shared, mine.ToJson());
        var got = store.Import(shared);
        Assert.Equal(mine.Name + " 2", got.Name);
        Assert.NotEqual(mine.File, got.File);
        Assert.NotSame(got, store.Active);
        Assert.Equal(mine.ToJson().Replace(mine.Name, got.Name), got.ToJson());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"filters":[{"action":99}]}""")]
    public void BadImportsAreRefused(string text)
    {
        var store = new FilterStore(_folder);
        var file = Path.Combine(_folder, "bad.txt");
        File.WriteAllText(file, text);
        Assert.Throws<IOException>(() => store.Import(file));
        Assert.Equal(2, store.Sets.Count);
    }

    [Fact]
    public void ABrokenFileIsReportedAndLeftAlone()
    {
        var file = Path.Combine(_folder, "broken.json");
        File.WriteAllText(file, "{ oops");
        var store = new FilterStore(_folder);
        Assert.Single(store.Problems);
        Assert.Equal(2, store.Sets.Count);
        Assert.Equal("{ oops", File.ReadAllText(file));
    }

    [Fact]
    public void TheWindowOpensAndDuplicatesForEditing()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var store = new FilterStore(_folder);
                var applied = 0;
                var window = new FilterWindow(store, () => ItemParser.Parse(TestData.Text("fixtureA.txt")), () => applied++)
                    { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Settle();
                Picture(window, "builtin");
                window.DuplicateSet();
                Settle();
                Picture(window, "copy");
                Assert.Equal("Standard copy", store.Active.Name);
                Assert.Same(store.Active, window.Viewed);
                Assert.True(applied > 0);
                window.Show(Verdict.Check, 3);
                Settle();
                Picture(window, "check");
                window.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Set STASHTAGGER_PICTURES to a folder to see the window.</summary>
    private static void Picture(FilterWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is not { } folder) return;
        window.SavePicture(Path.Combine(folder, name + ".png"));
    }
}
