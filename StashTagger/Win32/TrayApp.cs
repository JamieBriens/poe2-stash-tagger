using Microsoft.VisualBasic.FileIO;
using StashTagger.Core;
using StashTagger.Setup;

namespace StashTagger.Win32;

/// <summary>Wires the controller to Windows and shows the tray icon.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private sealed class OneShot : IOneShot
    {
        private readonly System.Windows.Forms.Timer _timer = new();
        private Action? _elapsed;

        public OneShot() => _timer.Tick += (_, _) => { _timer.Stop(); _elapsed?.Invoke(); };

        public void Start(int milliseconds, Action elapsed)
        {
            _timer.Stop();
            (_elapsed, _timer.Interval) = (elapsed, milliseconds);
            _timer.Start();
        }

        public void Cancel() => _timer.Stop();
    }

    private const string Disclaimer = "This product isn't affiliated with or endorsed by Grinding Gear Games in any way.";
    private static readonly string SearchesPath = Path.Combine(AppOptions.DataFolder, "searches.json");

    private static readonly string ValuesPath = Path.Combine(AppOptions.DataFolder, "values.json");
    private static readonly string IconsPath = Path.Combine(AppOptions.DataFolder, "icons.json");

    private readonly AppOptions _appOptions = AppOptions.Load();
    private readonly System.Net.Http.HttpClient _web = Updates.Client();
    private readonly Settings _settings = new();
    private KeySet? _keys;
    private readonly List<Action> _ticks = []; // the settings window changes the same things as the tray menu
    private UI.Toast? _toast;
    private UI.Toast? _offer;
    private IntPtr _greeted;
    private bool _ticked;

    private static readonly string TradeOptionsPath = Path.Combine(Path.GetDirectoryName(FilterStore.DefaultFolder)!, "market.json");

    private readonly NotifyIcon _tray;
    private readonly GameWindow _game = new();
    private readonly OverlayWindow _overlay;
    private readonly ClipboardListener _clipboard = new();
    private readonly System.Windows.Forms.Timer _follow = new() { Interval = 150 };
    private readonly HintWindow? _hints;
    private readonly InputHook? _hook;
    private readonly FilterStore? _store;
    private readonly Controller? _controller;
    private UI.FilterWindow? _window;
    private UI.TradeWindow? _trade;
    private readonly TradeSite _site = new();
    private readonly TradeSearch _search;
    private readonly TradeOptions _tradeOptions = TradeOptions.Load(TradeOptionsPath);

    public TrayApp()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"StashTagger {Updates.Name}") { Enabled = false });
        menu.Items.Add("Filters...", null, (_, _) => OpenFilters());
        menu.Items.Add("Settings...", null, (_, _) => OpenFilters(general: true));
        menu.Opening += (_, _) => _ticks.ForEach(tick => tick());
        menu.Items.Add(StashMenu());
        var rewards = new ToolStripMenuItem("Show exchange values of gems, currency and expedition rewards") { CheckOnClick = true, Checked = _appOptions.RewardValues };
        rewards.CheckedChanged += (_, _) => { _appOptions.RewardValues = rewards.Checked; _appOptions.Save(); };
        _ticks.Add(() => rewards.Checked = _appOptions.RewardValues);
        menu.Items.Add(rewards);
        var hints = new ToolStripMenuItem("Show keys beside the mouse") { CheckOnClick = true, Checked = _appOptions.KeyHints };
        hints.CheckedChanged += (_, _) => { _appOptions.KeyHints = hints.Checked; _appOptions.Save(); };
        _ticks.Add(() => hints.Checked = _appOptions.KeyHints);
        menu.Items.Add(hints);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Check for updates now", null, (_, _) => CheckForUpdates(true));
        var auto = new ToolStripMenuItem("Check for updates when starting") { CheckOnClick = true, Checked = _appOptions.CheckForUpdates };
        auto.CheckedChanged += (_, _) => { _appOptions.CheckForUpdates = auto.Checked; _appOptions.Save(); };
        _ticks.Add(() => auto.Checked = _appOptions.CheckForUpdates);
        menu.Items.Add(auto);
        var tests = new ToolStripMenuItem("Get test versions too");
        tests.Click += (_, _) => ChooseTests(!_appOptions.WantsTests(Updates.Current));
        menu.Opening += (_, _) => tests.Checked = _appOptions.WantsTests(Updates.Current); // the filter window can change it too
        menu.Items.Add(tests);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        _tray = new NotifyIcon { Icon = (Environment.ProcessPath is { } exe ? Icon.ExtractAssociatedIcon(exe) : null) ?? SystemIcons.Application, Text = "StashTagger", ContextMenuStrip = menu, Visible = true };

        _search = new TradeSearch(_site, () => DateTime.UtcNow, time => Task.Delay(time));
        _search.KeepIn(Kept(SearchesPath), text => Keep(SearchesPath, text));
        _overlay = new OverlayWindow(_game);
        _ = _overlay.Handle; // also the marshalling target for hook actions

        try
        {
            _store = new FilterStore(FilterStore.DefaultFolder,
                file => FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
            if (_store.Problems.Count > 0)
                MessageBox.Show("These filter sets couldn't be read and were left alone:\n\n" + string.Join("\n", _store.Problems), "StashTagger");
            var settings = _settings = Settings.Parse(File.ReadAllText(AppOptions.SettingsFile(AppContext.BaseDirectory, AppOptions.DataFolder)));
            CopyChord.Parse(settings.CopyChord);
            var keys = _keys = KeySet.From(settings);
            var text = new WindowsText();
            var values = new CurrencyValues(_site, () => DateTime.UtcNow);
            values.KeepIn(Kept(ValuesPath), kept => Keep(ValuesPath, kept));
            var controller = _controller = new Controller(new ScreenCapture(_game, () => _hints?.OutOfThePicture()), _clipboard, new CopySender(settings.CopyChord),
                _overlay, new OneShot(), () => _game.Client.Size, settings, () => _store.Active, new OneShot(),
                new IconMemory(Kept(IconsPath), text => Keep(IconsPath, text)), _appOptions.HasTab,
                () => Native.GetCursorPos(out var p) ? new Point(p.X - _game.Client.X, p.Y - _game.Client.Y) : default, () => _appOptions.RewardValues ? text : null, () => _appOptions.RewardValues);
            _hints = new HintWindow(_game, p => _trade?.IsMouseOver == true ? null : controller.Under(p), settings.TagKey, settings.ClearKey);
            controller.LookedUp += ShowMarket;
            controller.RewardsFound += async found => await values.Fill(found, _tradeOptions.League, valued => controller.SetRewards(found, valued));
            controller.TabCounted += async counted => controller.SetTotal(counted, await values.Total(counted, _tradeOptions.League));
            controller.Exchanged += async item => { var (shown, status) = await values.Of(item, _tradeOptions.League); controller.SetValue(item, shown, status); };
            LabelPrices.Start(controller, _search, () => _store.Active, _tradeOptions);
            _clipboard.Changed += controller.ClipboardChanged;
            _clipboard.Changed += () => _window?.ItemChanged(); // shows the item just read; reads nothing itself
            var opening = new OneShot();
            var log = new GameLog();
            _hook = new InputHook(new TriggerState(keys.Bindings), _game.IsForeground, (action, screenPoint) =>
                _overlay.BeginInvoke(() =>
                {
                    if (!_game.IsForeground()) return;
                    _toast?.Close(); // out of the way, and out of the picture
                    _game.Refresh();
                    if (action == TriggerAction.OpenFilters)
                    {
                        OpenFilters();
                        return;
                    }
                    opening.Cancel(); // this press has its own picture
                    var origin = _game.Client.Location;
                    controller.Handle(action, new Point(screenPoint.X - origin.X, screenPoint.Y - origin.Y));
                }),
                Watched(keys),
                key => _overlay.BeginInvoke(() =>
                {
                    if (_keys.Closing.Contains((int)key)) controller.Closing(key);
                    // The one picture for this press, once the panel has stopped moving.
                    else opening.Start(400, () => { _game.Refresh(); controller.InventoryKey(); });
                }),
                (screenPoint, market) => _overlay.BeginInvoke(() =>
                {
                    var origin = _game.Client.Location;
                    controller.Clicked(new Point(screenPoint.X - origin.X, screenPoint.Y - origin.Y), market);
                    // The stash opens with a click, and the inventory with it. One picture per click, never outside towns and hideouts.
                    if (!market && _appOptions is { StashLabels: true, StashLabelsOnClick: true } && controller.MayHaveOpened && log.InTown(_game.Log))
                        opening.Start(800, () => { if (!controller.MayHaveOpened) return; _game.Refresh(); controller.InventoryKey(); });
                }),
                () => { if (controller.ShowsValues) _overlay.BeginInvoke(controller.Leaving); });
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "StashTagger");
            Environment.Exit(1);
        }

        // Window position only; nothing here reads the screen or clipboard.
        _follow.Tick += (_, _) => { _game.Refresh(); _overlay.Sync(); _hints?.Run(_game.Active && _appOptions.KeyHints); Greet(); };
        _follow.Start();

        try { if (Directory.Exists(Updates.DownloadFolder)) Directory.Delete(Updates.DownloadFolder, true); } // our own, from the last update
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (_appOptions.CheckForUpdates) CheckForUpdates(false);
    }

    private static string? Kept(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void Keep(string file, string text)
    {
        try { Directory.CreateDirectory(AppOptions.DataFolder); File.WriteAllText(file, text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // kept for this run anyway
    }

    /// <summary>On or off, and which kinds have a tab: the game doesn't say which affinities are set.</summary>
    private ToolStripMenuItem StashMenu()
    {
        var menu = new ToolStripMenuItem("Label currency for stash tabs");
        var on = new ToolStripMenuItem("On") { CheckOnClick = true, Checked = _appOptions.StashLabels };
        on.CheckedChanged += (_, _) => { _appOptions.StashLabels = on.Checked; _appOptions.Save(); };
        _ticks.Add(() => on.Checked = _appOptions.StashLabels);
        menu.DropDownItems.Add(on);
        var click = new ToolStripMenuItem("Also when a click opens the stash (towns and hideouts)") { CheckOnClick = true, Checked = _appOptions.StashLabelsOnClick };
        click.CheckedChanged += (_, _) => { _appOptions.StashLabelsOnClick = click.Checked; _appOptions.Save(); };
        _ticks.Add(() => click.Checked = _appOptions.StashLabelsOnClick);
        menu.DropDownItems.Add(click);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("I have a tab for:") { Enabled = false });
        foreach (var kind in StashTabs.Kinds)
        {
            var one = new ToolStripMenuItem(kind) { CheckOnClick = true, Checked = _appOptions.NoTabFor?.Contains(kind) != true };
            one.CheckedChanged += (_, _) =>
            {
                _appOptions.NoTabFor = [.. (_appOptions.NoTabFor ?? []).Where(k => k != kind), .. one.Checked ? Array.Empty<string>() : [kind]];
                _appOptions.Save();
            };
            _ticks.Add(() => one.Checked = _appOptions.NoTabFor?.Contains(kind) != true);
            menu.DropDownItems.Add(one);
        }
        // Several can be ticked in one go.
        menu.DropDown.Closing += (_, e) => e.Cancel = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked;
        return menu;
    }

    private string KeyList()
    {
        var tag = KeyChoice.Name(_settings.TagKey);
        return $"{tag} on an item: label it\nAlt + {tag}: label it with a price\nCtrl + {tag}: market search\nShift + {tag}: filters and settings\n"
            + (_settings.InventoryKey.Trim().Length == 0 ? "" : $"{KeyChoice.Name(_settings.InventoryKey)} (inventory): label currency for stash tabs\n")
            + $"{KeyChoice.Name(_settings.ClearKey)}: clear the labels";
    }

    private static HashSet<int> Watched(KeySet keys) => [.. keys.Closing, keys.Inventory];

    private static string SettingsFile => AppOptions.SettingsFile(AppContext.BaseDirectory, AppOptions.DataFolder);

    /// <summary>Written to settings.json first, then used: what couldn't be kept isn't changed either.</summary>
    private void Change(string name, object value)
    {
        var changed = KeyChoice.Write(File.ReadAllText(SettingsFile), name, value);
        File.WriteAllText(SettingsFile, changed);
        // Only this one: other edits to the file wait for a restart, as it says there.
        typeof(Settings).GetProperties().Single(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).SetValue(_settings, value);
        var keys = _keys = KeySet.From(_settings);
        _hook?.Use(new TriggerState(keys.Bindings), Watched(keys));
        _hints?.UseKeys(_settings.TagKey, _settings.ClearKey);
    }

    /// <summary>A few seconds of "it's on": over the game when it first comes to the front, or on the desktop until then.</summary>
    private void Greet()
    {
        var first = !_ticked;
        _ticked = true;
        if (_game.Active && _game.Handle != _greeted)
        {
            _greeted = _game.Handle;
            Pop(new UI.Toast("StashTagger is on", KeyList(), Disclaimer), new Rectangle(_game.Client.Location, _game.Client.Size), false, 6);
        }
        else if (first)
            Pop(new UI.Toast("StashTagger is running", "It's in the tray, and wakes up when Path of Exile 2 is in front.", Disclaimer),
                Screen.FromPoint(Cursor.Position).WorkingArea, true, 5);
    }

    private void Pop(UI.Toast toast, Rectangle area, bool corner, int seconds)
    {
        _toast?.Close();
        _toast = toast;
        toast.Closed += (_, _) => { if (_toast == toast) _toast = null; };
        toast.Show(area, corner, TimeSpan.FromSeconds(seconds));
    }

    private void OpenSettings()
    {
        var file = SettingsFile;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe") { ArgumentList = { file } })?.Dispose();
    }

    /// <summary>Looks at once, as whoever changes this wants that version now.</summary>
    private void ChooseTests(bool tests)
    {
        _appOptions.TestVersions = tests;
        _appOptions.Save();
        CheckForUpdates(true);
    }

    /// <param name="asked">The user asked just now, so they get an answer either way.</param>
    private async void CheckForUpdates(bool asked)
    {
        var updates = new Updates(_web, Updates.Current);
        var tests = _appOptions.WantsTests(Updates.Current);
        Release? release = null;
        string? problem = null;
        try { release = await updates.Check(tests, back: asked); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { problem = "GitHub couldn't be reached. Try again later."; }
        if (_closed || tests != _appOptions.WantsTests(Updates.Current)) return; // changed meanwhile: another check is on its way
        var corner = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (release == null)
        {
            if (asked) Pop(new UI.Toast("Updates", problem ?? $"You have the latest {(tests ? "test version" : "version")}, {Updates.Name}."), corner, true, 5);
            return;
        }
        _offer?.Close();
        // A copy that isn't installed has nothing to update in place, so it only gets the page.
        var installed = string.Equals(Environment.ProcessPath, InstallPlaces.Real.Exe, StringComparison.OrdinalIgnoreCase);
        UI.Toast? offer = null;
        offer = _offer = new UI.Toast(release.Back ? $"Go back to StashTagger {release.Number}?" : $"StashTagger {release.Number} is out",
            (release.Back ? $"That is the latest release. You have the test version {Updates.Name}." : release.Number.IsTest ? $"This is a test version, so things may go wrong. You have {Updates.Name}." : $"You have {Updates.Name}.")
                + " Your filters and settings stay as they are.", null,
            installed ? (release.Back ? "Go back" : "Update", "Primary", () => Update(updates, release, offer!)) : ("Get it", "Primary", () => { OpenLink(release.Page); offer!.Close(); }),
            ("What's new", "Ghost", () => OpenLink(release.Page)), ("Later", "Quiet", () => offer!.Close()));
        offer.Closed += (_, _) => { if (_offer == offer) _offer = null; };
        offer.Show(corner, true, TimeSpan.Zero);
    }

    private async void Update(Updates updates, Release release, UI.Toast card)
    {
        try
        {
            var shown = -1;
            card.Say("Downloading...", false);
            var file = await updates.Download(release, Updates.DownloadFolder, p => { if (p != shown) card.Say($"Downloading... {shown = p}%", false); });
            if (_closed || _offer != card) return; // closed meanwhile: they changed their mind
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { ArgumentList = { "--update" }, UseShellExecute = false })?.Dispose();
            ExitThread(); // setup waits for this, then starts the new one
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or InvalidDataException
            or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!_closed && _offer == card) card.Say("The update didn't work: " + e.Message, true);
        }
    }

    /// <summary>From another thread: setup is waiting to replace or remove the program.</summary>
    public void CloseSoon()
    {
        try { _overlay.BeginInvoke(ExitThread); }
        catch (InvalidOperationException) { } // closing already
    }

    private bool _closed;

    /// <summary>Our own window only: nothing is read and nothing is sent to the game.</summary>
    private void OpenFilters(bool general = false)
    {
        if (_store == null || _controller == null) return;
        if (_window == null)
        {
            // Opens on the monitor the mouse is on, which is the game's.
            _window = new UI.FilterWindow(_store, () => _controller.LastItem, _controller.FiltersChanged) { Topmost = true };
            _window.Use(new UI.GeneralSettings
            {
                Options = _appOptions, Settings = _settings, Change = Change, Save = _appOptions.Save, Version = Updates.Name,
                ChooseTests = ChooseTests, Check = () => CheckForUpdates(true), OpenFile = OpenSettings,
            });
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_window); // typing needs this beside WinForms
            var back = _game.Handle;
            _window.Closed += (_, _) =>
            {
                _window = null;
                if (back != IntPtr.Zero) Native.SetForegroundWindow(back);
            };
            _window.Show();
        }
        if (general) _window.Turn(true);
        _window.Activate();
        Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(_window).Handle);
    }

    private void ShowMarket(ParsedItem item)
    {
        if (_trade == null)
        {
            _trade = new UI.TradeWindow(item, _tradeOptions, () => _store!.Active, _search.Ask, OpenLink, () =>
            {
                try { _tradeOptions.Save(TradeOptionsPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // used for this run anyway
            }) { Topmost = true, ShowActivated = false };
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_trade);
            _trade.Closed += (_, _) => _trade = null;
            _trade.Show();
            // In the middle of the game, between the stash and the inventory.
            var window = new System.Windows.Interop.WindowInteropHelper(_trade).Handle;
            var area = new Rectangle(_game.Client.Location, _game.Client.Size);
            Native.GetWindowRect(window, out var at);
            Native.SetWindowPos(window, IntPtr.Zero, area.Left + (area.Width - (at.Right - at.Left)) / 2, area.Top + 40, 0, 0, 0x0001 | 0x0004 | 0x0010 /* same size, order and focus */);
        }
        else _trade.ShowItem(item);
        if (_tradeOptions.SearchAtOnce) _trade.Search();
    }

    /// <summary>Hands the link to the user's own browser.</summary>
    private static void OpenLink(string link)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(e.Message, "StashTagger"); }
    }

    protected override void ExitThreadCore()
    {
        if (_closed) return;
        _closed = true;
        _toast?.Close();
        _offer?.Close();
        _web.Dispose();
        _trade?.Close();
        _site.Dispose();
        _follow.Stop();
        _window?.Close();
        _hook?.Dispose();
        _clipboard.Dispose();
        _hints?.Dispose();
        _overlay.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
