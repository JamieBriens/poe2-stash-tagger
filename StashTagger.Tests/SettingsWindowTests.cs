using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using StashTagger.Setup;
using StashTagger.UI;

namespace StashTagger.Tests;

public sealed class SettingsWindowTests
{
    [Fact]
    public void OnlyTheChosenValueChangesInTheFile()
    {
        var file = TestData.Text("settings.json");
        var changed = KeyChoice.Write(file, KeyChoice.Tag, "F6");
        Assert.Equal(file.Replace("\"tagKey\": \"XButton1\"", "\"tagKey\": \"F6\""), changed);
        changed = KeyChoice.Write(KeyChoice.Write(changed, "scanWithFirstItem", true), KeyChoice.Inventory, "");
        Assert.Equal(file.Replace("\"XButton1\",", "\"F6\",").Replace("Item\": false", "Item\": true").Replace("\"inventoryKey\": \"I\"", "\"inventoryKey\": \"\""), changed);
        var s = Settings.Parse(changed);
        Assert.Equal(("F6", "", true, "F8"), (s.TagKey, s.InventoryKey, s.ScanWithFirstItem, s.ClearKey));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ \"clearKey\": \"F7\" }")]
    [InlineData("// \"tagKey\": \"F1\" { was mine\n{\n  // \"tagKey\": \"F2\",\n  \"clearKey\": \"F7\"\n}")]
    [InlineData("{\"clearKey\":\"F7\",\"tagKey\":\"F3\",\"statusMs\":5}")]
    public void AMissingValueIsAddedAndCommentsAreNotTakenForOne(string file)
    {
        var changed = KeyChoice.Write(file, KeyChoice.Tag, "Insert");
        Assert.Equal("Insert", Settings.Parse(changed).TagKey);
        Assert.Equal(Settings.Parse(file).ClearKey, Settings.Parse(changed).ClearKey);
        foreach (var comment in file.Split('\n').Where(l => l.TrimStart().StartsWith("//"))) Assert.Contains(comment, changed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"tagKey\": \"F3\", oops")]
    public void ABrokenFileIsLeftAlone(string file) => Assert.Throws<InvalidDataException>(() => KeyChoice.Write(file, KeyChoice.Tag, "F6"));

    [Theory]
    [InlineData(KeyChoice.Tag, Keys.XButton2, true)]
    [InlineData(KeyChoice.Tag, Keys.MButton, true)]
    [InlineData(KeyChoice.Tag, Keys.XButton1, true)] // what it is already
    [InlineData(KeyChoice.Tag, Keys.F8, false)]      // clears
    [InlineData(KeyChoice.Clear, Keys.XButton1, false)]
    [InlineData(KeyChoice.Tag, Keys.I, false)]       // the inventory
    [InlineData(KeyChoice.Inventory, Keys.B, true)]
    [InlineData(KeyChoice.Tag, Keys.Space, false)]   // closes the stash
    [InlineData(KeyChoice.Tag, Keys.LButton, false)]
    [InlineData(KeyChoice.Tag, Keys.LShiftKey, false)]
    public void AKeyCanOnlyDoOneThing(string what, Keys key, bool fine) => Assert.Equal(fine, KeyChoice.Problem(new Settings(), what, (int)key) == null);

    [Fact]
    public void EveryKeyThatCanBeChosenCanBeReadBack()
    {
        foreach (var code in Enumerable.Range(1, 254).Where(c => Enum.IsDefined((Keys)c)))
            Assert.Equal(code, InputCodes.Parse(KeyChoice.Word(code)));
        var keys = KeySet.From(new Settings { TagKey = "Middle", InventoryKey = "" });
        Assert.Equal((StashTagger.Core.TriggerAction.Tag, 0), (keys.Bindings[(int)Keys.MButton], keys.Inventory));
        Assert.DoesNotContain((int)Keys.XButton1, keys.Bindings.Keys);
        Assert.Equal(["Side button (M4)", "Middle button", "5", "F6", "Off"], new[] { "XButton1", "Middle", "D5", "F6", "" }.Select(KeyChoice.Name));
    }

    [Fact]
    public void AKeyIsChosenByPressingIt()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var (settings, changes) = (new Settings(), new List<(string, object)>());
                var window = new FilterWindow(new FilterStore(Path.Combine(Path.GetTempPath(), "StashTagger-no-such-folder")), () => null, () => { })
                    { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false };
                window.Use(new GeneralSettings
                {
                    Options = new AppOptions(), Settings = settings, Save = () => { }, Version = "1.2.3", ChooseTests = _ => { }, Check = () => { }, OpenFile = () => { },
                    Change = (name, value) => { changes.Add((name, value)); if (name == KeyChoice.Tag) settings.TagKey = (string)value; },
                });
                window.Show();
                Settle(window, "filters");
                window.Turn(true);
                Settle(window, "general");
                window.Pressed((int)Keys.F6); // nothing was asked
                Assert.Empty(changes);
                window.AskKey(KeyChoice.Tag);
                Settle(window, "asking");
                window.Pressed((int)Keys.XButton2);
                window.Pressed((int)Keys.F6);
                Assert.Equal([(KeyChoice.Tag, "XButton2")], changes);
                Settle(window, "chosen");
                window.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    /// <summary>Set STASHTAGGER_PICTURES to a folder to see the window.</summary>
    private static void Settle(FilterWindow window, string name)
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder) window.SavePicture(Path.Combine(folder, "settings-" + name + ".png"));
    }
}
