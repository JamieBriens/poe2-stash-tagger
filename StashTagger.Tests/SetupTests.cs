using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.Win32;
using StashTagger.Setup;
using StashTagger.UI;

namespace StashTagger.Tests;

/// <summary>Everything happens in a throwaway folder and a throwaway registry key.</summary>
public sealed class SetupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("stashtagger-test-").FullName;
    private readonly string _key = @"Software\StashTagger-test-" + Guid.NewGuid().ToString("N");
    private readonly InstallPlaces _places;

    public SetupTests()
    {
        string Make(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        _places = new InstallPlaces(Path.Combine(_root, "Programs & 100% ünï", "StashTagger"), Make("Start menü"), Make("Desktop"), _key + @"\Run", _key + @"\Uninstall");
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
        Directory.Delete(_root, true);
    }

    private string Program(string text)
    {
        var file = Path.Combine(_root, "StashTagger-Setup.exe");
        File.WriteAllText(file, text);
        return file;
    }

    private string? Entry(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_places.UninstallKey);
        return key?.GetValue(name)?.ToString();
    }

    [Fact]
    public void InstallsUpdatesAndRemovesOnlyItsOwn()
    {
        Install.Put(Program("one"), "1.0.0", _places, true, true);
        Assert.Equal("one", File.ReadAllText(_places.Exe));
        Assert.True(File.Exists(_places.StartMenuLink) && File.Exists(_places.DesktopLink) && File.Exists(_places.Notices));
        Assert.True(Install.StartsWithWindows(_places));
        Assert.Equal(("1.0.0", $"\"{_places.Exe}\" --uninstall"), (Entry("DisplayVersion"), Entry("UninstallString")));

        File.Delete(_places.DesktopLink); // the user didn't want it after all
        Install.Put(Program("two"), "1.1.0", _places, null, null);
        Assert.Equal(("two", "1.1.0"), (File.ReadAllText(_places.Exe), Entry("DisplayVersion")));
        Assert.False(File.Exists(_places.DesktopLink)); // an update doesn't bring it back
        Assert.True(Install.StartsWithWindows(_places));
        Assert.Equal(2, Directory.GetFiles(_places.Folder).Length); // nothing half copied left behind

        var mine = Path.Combine(_places.Folder, "my notes.txt");
        File.WriteAllText(mine, "keep");
        using (var clean = Install.Remove(_places)) Assert.True(clean!.WaitForExit(20000));
        Assert.Equal([mine], Directory.GetFiles(_places.Folder));
        Assert.False(File.Exists(_places.StartMenuLink) || Install.StartsWithWindows(_places));
        Assert.Null(Entry("DisplayName"));

        File.Delete(mine);
        Install.Put(Program("three"), "1.0.0", _places, false, false);
        using (var clean = Install.Remove(_places)) Assert.True(clean!.WaitForExit(20000));
        Assert.False(Directory.Exists(_places.Folder));
    }

    [Fact]
    public void TheShortcutStartsTheInstalledProgram()
    {
        Install.Put(Program("one"), "1.0.0", _places, false, false);
        Assert.False(File.Exists(_places.DesktopLink));
        Assert.Equal(_places.Exe, Install.Target(_places.StartMenuLink));
    }

    [Fact]
    public void AFailedUpdateLeavesTheOldProgram()
    {
        Install.Put(Program("one"), "1.0.0", _places, false, false);
        Assert.ThrowsAny<IOException>(() => Install.Put(Path.Combine(_root, "missing.exe"), "1.1.0", _places, null, null));
        Assert.Equal(("one", "1.0.0"), (File.ReadAllText(_places.Exe), Entry("DisplayVersion")));
    }

    [Fact]
    public void SetupCanAskTheRunningOneToClose()
    {
        var name = "StashTagger-test-" + Guid.NewGuid().ToString("N");
        using var ready = new ManualResetEventSlim();
        using var close = new ManualResetEventSlim();
        var running = new Thread(() =>
        {
            using var one = new OneAtATime(name);
            Assert.True(one.Take(TimeSpan.Zero));
            one.WhenAskedToClose(close.Set);
            ready.Set();
            close.Wait(10000);
        });
        running.Start();
        ready.Wait();
        using (var second = new OneAtATime(name)) Assert.False(second.Take(TimeSpan.Zero));
        using (var setup = new OneAtATime(name)) Assert.True(setup.TakeOver(TimeSpan.FromSeconds(10)));
        running.Join();
    }

    [Fact]
    public void AVersionThatCannotBeAskedIsReportedNotWaitedFor()
    {
        var name = "StashTagger-test-" + Guid.NewGuid().ToString("N");
        using var old = new Mutex(false, $@"Local\{name}");
        using var held = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var running = new Thread(() => { old.WaitOne(); held.Set(); done.Wait(); old.ReleaseMutex(); });
        running.Start();
        held.Wait();
        using (var setup = new OneAtATime(name)) Assert.False(setup.TakeOver(TimeSpan.FromSeconds(10)));
        done.Set();
        running.Join();
    }

    [Fact]
    public void SettingsComeFromBesideTheProgramOrTheUsersOwnFolder()
    {
        var (program, data) = (Directory.CreateDirectory(Path.Combine(_root, "p")).FullName, Path.Combine(_root, "d"));
        var own = AppOptions.SettingsFile(program, data);
        Assert.Equal(Path.Combine(data, "settings.json"), own);
        Assert.Equal("XButton1", Settings.Parse(File.ReadAllText(own)).TagKey);
        File.WriteAllText(own, "{\"tagKey\":\"F6\"}");
        Assert.Equal("F6", Settings.Parse(File.ReadAllText(AppOptions.SettingsFile(program, data))).TagKey); // never written over
        File.WriteAllText(Path.Combine(program, "settings.json"), "{}");
        Assert.Equal(Path.Combine(program, "settings.json"), AppOptions.SettingsFile(program, data));
    }

    private sealed class Web(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(answer(request.RequestUri!.ToString()));
    }

    private static readonly byte[] Setup = RandomNumberGenerator.GetBytes(300_000);
    private const string Good = "https://github.com/JamieBriens/poe2-stash-tagger/releases/download/v1.2.0/StashTagger-Setup.exe";

    private static string Json(string tag = "v1.2.0", string name = "StashTagger-Setup.exe", string url = Good, string? digest = null) =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"notes.txt"},{"name":"{{name}}","browser_download_url":"{{url}}","size":{{Setup.Length}},"digest":"{{digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant()}}"}]}""";

    private static Updates From(string json, byte[]? file = null, HttpStatusCode status = HttpStatusCode.OK, string current = "1.1.0") =>
        new(new HttpClient(new Web(url => url.StartsWith("https://api.github.com/") ? new(status) { Content = new StringContent(json) }
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(file ?? Setup) })), Number.Parse(current)!.Value);

    [Theory]
    [InlineData("v1.0.0", false)] // what is public while 1.1.0 is being tested
    [InlineData("v1.1.0", true)]
    [InlineData("v1.1.1", true)]
    public async Task ATestBuildIsOfferedTheRealVersionButNothingOlder(string tag, bool offered) =>
        Assert.Equal(offered, await From(Json(tag), current: "1.1.0-rc.2").Check() != null);

    [Fact]
    public async Task ANewerReleaseIsDownloadedAndChecked()
    {
        var updates = From(Json());
        var release = await updates.Check();
        Assert.Equal("1.2.0", release!.Number.ToString());
        var percent = 0;
        var file = await updates.Download(release, Path.Combine(_root, "update"), p => percent = p);
        Assert.Equal(Setup, File.ReadAllBytes(file));
        Assert.Equal(100, percent);
    }

    /// <summary>Releases as GitHub lists them: newest first by date, which isn't always the highest number.</summary>
    [Theory]
    [InlineData("1.1.0", true, "1.1.1-rc.10")]      // rc.10 is after rc.9
    [InlineData("1.1.1-rc.9", true, "1.1.1-rc.10")]
    [InlineData("1.1.1-rc.10", true, null)]
    [InlineData("1.1.1", true, null)]               // the real one is after all its tests
    [InlineData("1.0.0", true, "1.1.1-rc.10")]
    public async Task TestVersionsAreOfferedToThoseWhoWantThem(string current, bool tests, string? offered)
    {
        var all = "[" + string.Join(",", new[] { "v1.0.0", "v1.1.1-rc.9", "v1.1.1-rc.10", "v1.1.0", "nightly" }.Select(t => Json(t))) + "," + Json("v9.0.0").Replace("{\"tag_name\"", "{\"draft\":true,\"tag_name\"") + "]";
        Assert.Equal(offered, (await From(all, current: current).Check(tests, back: true))?.Number.ToString());
    }

    [Fact]
    public async Task ATestVersionCanGoBackToTheReleaseButOnlyWhenAsked()
    {
        var release = await From(Json("v1.1.0"), current: "1.1.1-rc.2").Check(back: true);
        Assert.Equal(("1.1.0", true), (release!.Number.ToString(), release.Back));
        Assert.EndsWith("/releases/tag/v1.1.0", release.Page);
        Assert.Null(await From(Json("v1.1.0"), current: "1.1.1-rc.2").Check());
        Assert.Null(await From(Json("v1.0.0"), current: "1.1.0").Check(back: true)); // a release never goes back
        Assert.False((await From(Json("v1.1.1"), current: "1.1.1-rc.2").Check(back: true))!.Back);
        Assert.Null(await From(Json("v1.2.0-rc.1")).Check()); // a test version is never taken for a release
    }

    [Fact]
    public void WhoeverRunsATestVersionGetsTheNextUntilTheyChoose()
    {
        var (test, real) = (Number.Parse("1.1.1-rc.2")!.Value, Number.Parse("1.1.1")!.Value);
        Assert.Equal((true, false), (new AppOptions().WantsTests(test), new AppOptions().WantsTests(real)));
        Assert.Equal((false, true), (new AppOptions { TestVersions = false }.WantsTests(test), new AppOptions { TestVersions = true }.WantsTests(real)));
    }

    [Fact]
    public async Task ReleasesThatAreNotNewerOrNotOursAreIgnored()
    {
        Assert.Null(await From(Json("v1.1.0")).Check());
        Assert.Null(await From(Json("v1.0.9")).Check());
        Assert.NotNull(await From(Json("v1.10.0")).Check()); // not compared as text
        Assert.Null(await From(Json("nightly")).Check());
        Assert.Null(await From(Json(name: "Other.exe")).Check());
        Assert.Null(await From(Json(url: "https://example.com/StashTagger-Setup.exe")).Check());
        Assert.Null(await From(Json(url: "https://github.com/Someone/poe2-stash-tagger/releases/download/v1.2.0/StashTagger-Setup.exe")).Check());
        Assert.Null(await From(Json(digest: "")).Check());
        Assert.Null(await From("not json").Check());
        Assert.Null(await From("{}", status: HttpStatusCode.NotFound).Check()); // nothing released yet
        await Assert.ThrowsAsync<HttpRequestException>(() => From("{}", status: HttpStatusCode.Forbidden).Check());
    }

    [Theory]
    [InlineData(0)]   // one byte changed
    [InlineData(-1)]  // cut short
    [InlineData(1)]   // longer
    public async Task ADownloadThatIsNotTheReleasedFileIsThrownAway(int longer)
    {
        var bad = Setup.ToArray();
        if (longer == 0) bad[1000] ^= 1;
        Array.Resize(ref bad, bad.Length + longer);
        var updates = From(Json(), bad);
        var folder = Path.Combine(_root, "update");
        var release = (await updates.Check())!;
        await Assert.ThrowsAsync<InvalidDataException>(() => updates.Download(release, folder, _ => { }));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void TheWindowsDraw()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var clicked = 0;
                var windows = new (string, ThemedWindow)[]
                {
                    ("setup", SetupWindow.ToInstall("1.0.0", _places, (_, _) => null)), ("remove", SetupWindow.ToRemove((_, _) => null)),
                    ("toast", new Toast("StashTagger is on", "Side button on an item: label it\nCtrl + Side button: market search\nShift + Side button: filters\nF8: clear the labels",
                        "This product isn't affiliated with or endorsed by Grinding Gear Games in any way.")),
                    ("offer", new Toast("StashTagger 1.1.0 is out", "You have 1.0.0. Your filters and settings stay as they are.", null,
                        ("Update", "Primary", () => clicked++), ("What's new", "Ghost", () => { }), ("Later", "Quiet", () => { }))),
                };
                foreach (var (name, window) in windows)
                {
                    (window.WindowStartupLocation, window.Left, window.Top, window.ShowInTaskbar, window.ShowActivated) = (System.Windows.WindowStartupLocation.Manual, -9000, -9000, false, false);
                    window.Show();
                    if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder) window.SavePicture(Path.Combine(folder, name + ".png"));
                    window.Close();
                }
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
