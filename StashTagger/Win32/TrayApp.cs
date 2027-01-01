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

    private readonly AppOptions _appOptions = AppOptions.Load();
    private readonly System.Net.Http.HttpClient _web = Updates.Client();
    private readonly string _keys = "";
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
        menu.Items.Add(new ToolStripMenuItem($"StashTagger {Updates.Current}") { Enabled = false });
        menu.Items.Add("Filters...", null, (_, _) => OpenFilters());
        menu.Items.Add("Keys and settings...", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Check for updates now", null, (_, _) => CheckForUpdates(true));
        var auto = new ToolStripMenuItem("Check for updates when starting") { CheckOnClick = true, Checked = _appOptions.CheckForUpdates };
        auto.CheckedChanged += (_, _) => { _appOptions.CheckForUpdates = auto.Checked; _appOptions.Save(); };
        menu.Items.Add(auto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        _tray = new NotifyIcon { Icon = (Environment.ProcessPath is { } exe ? Icon.ExtractAssociatedIcon(exe) : null) ?? SystemIcons.Application, Text = "StashTagger", ContextMenuStrip = menu, Visible = true };

        _search = new TradeSearch(_site, () => DateTime.UtcNow, time => Task.Delay(time));
        string? searches = null;
        try { searches = File.ReadAllText(SearchesPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _search.KeepIn(searches, text =>
        {
            try { Directory.CreateDirectory(AppOptions.DataFolder); File.WriteAllText(SearchesPath, text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
        _overlay = new OverlayWindow(_game);
        _ = _overlay.Handle; // also the marshalling target for hook actions

        try
        {
            _store = new FilterStore(FilterStore.DefaultFolder,
                file => FileSystem.DeleteFile(file, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
            if (_store.Problems.Count > 0)
                MessageBox.Show("These filter sets couldn't be read and were left alone:\n\n" + string.Join("\n", _store.Problems), "StashTagger");
            var settings = Settings.Parse(File.ReadAllText(AppOptions.SettingsFile(AppContext.BaseDirectory, AppOptions.DataFolder)));
            var tag = KeyName(settings.TagKey);
            _keys = $"{tag} on an item: label it\nCtrl + {tag}: market search\nShift + {tag}: filters\n{KeyName(settings.ClearKey)}: clear the labels";
            CopyChord.Parse(settings.CopyChord);
            var bindings = new Dictionary<int, TriggerAction>
            {
                [InputCodes.Parse(settings.TagKey)] = TriggerAction.Tag,
                [InputCodes.Parse(settings.ClearKey)] = TriggerAction.Clear,
                [InputCodes.Parse(settings.ToggleQuadKey)] = TriggerAction.ToggleQuad,
            };
            var controller = _controller = new Controller(new ScreenCapture(_game), _clipboard, new CopySender(settings.CopyChord),
                _overlay, new OneShot(), () => _game.Client.Size, settings, () => _store.Active, new OneShot());
            controller.LookedUp += ShowMarket;
            LabelPrices.Start(controller, _search, () => _store.Active, _tradeOptions);
            _clipboard.Changed += controller.ClipboardChanged;
            _clipboard.Changed += () => _window?.ItemChanged(); // shows the item just read; reads nothing itself
            _hook = new InputHook(new TriggerState(bindings), _game.IsForeground, (action, screenPoint) =>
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
                    var origin = _game.Client.Location;
                    controller.Handle(action, new Point(screenPoint.X - origin.X, screenPoint.Y - origin.Y));
                }),
                settings.CloseKeys.Select(InputCodes.Parse).ToHashSet(),
                key => _overlay.BeginInvoke(() => controller.Closing(key)),
                (screenPoint, market) => _overlay.BeginInvoke(() =>
                {
                    var origin = _game.Client.Location;
                    controller.Clicked(new Point(screenPoint.X - origin.X, screenPoint.Y - origin.Y), market);
                }));
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "StashTagger");
            Environment.Exit(1);
        }

        // Window position only; nothing here reads the screen or clipboard.
        _follow.Tick += (_, _) => { _game.Refresh(); _overlay.Sync(); Greet(); };
        _follow.Start();

        try { if (Directory.Exists(Updates.DownloadFolder)) Directory.Delete(Updates.DownloadFolder, true); } // our own, from the last update
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (_appOptions.CheckForUpdates) CheckForUpdates(false);
    }

    private static string KeyName(string key) => key.ToLowerInvariant() switch
    {
        "xbutton1" => "Side button", "xbutton2" => "Second side button", "middle" => "Middle button", _ => key,
    };

    /// <summary>A few seconds of "it's on": over the game when it first comes to the front, or on the desktop until then.</summary>
    private void Greet()
    {
        var first = !_ticked;
        _ticked = true;
        if (_game.Active && _game.Handle != _greeted)
        {
            _greeted = _game.Handle;
            Pop(new UI.Toast("StashTagger is on", _keys, Disclaimer), new Rectangle(_game.Client.Location, _game.Client.Size), false, 6);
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
        var file = AppOptions.SettingsFile(AppContext.BaseDirectory, AppOptions.DataFolder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe") { ArgumentList = { file } })?.Dispose();
    }

    /// <param name="asked">The user asked just now, so they get an answer either way.</param>
    private async void CheckForUpdates(bool asked)
    {
        var updates = new Updates(_web, Updates.Current);
        Release? release = null;
        string? problem = null;
        try { release = await updates.Check(); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { problem = "GitHub couldn't be reached. Try again later."; }
        if (_closed) return;
        var corner = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (release == null)
        {
            if (asked) Pop(new UI.Toast("Updates", problem ?? $"You have the latest version, {Updates.Current}."), corner, true, 5);
            return;
        }
        _offer?.Close();
        // A copy that isn't installed has nothing to update in place, so it only gets the page.
        var installed = string.Equals(Environment.ProcessPath, InstallPlaces.Real.Exe, StringComparison.OrdinalIgnoreCase);
        UI.Toast? offer = null;
        offer = _offer = new UI.Toast($"StashTagger {release.Version} is out", $"You have {Updates.Current}. Your filters and settings stay as they are.", null,
            installed ? ("Update", "Primary", () => Update(updates, release, offer!)) : ("Get it", "Primary", () => { OpenLink(Updates.Page); offer!.Close(); }),
            ("What's new", "Ghost", () => OpenLink(Updates.Page)), ("Later", "Quiet", () => offer!.Close()));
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
    private void OpenFilters()
    {
        if (_store == null || _controller == null) return;
        if (_window == null)
        {
            // Opens on the monitor the mouse is on, which is the game's.
            _window = new UI.FilterWindow(_store, () => _controller.LastItem, _controller.FiltersChanged) { Topmost = true };
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_window); // typing needs this beside WinForms
            var back = _game.Handle;
            _window.Closed += (_, _) =>
            {
                _window = null;
                if (back != IntPtr.Zero) Native.SetForegroundWindow(back);
            };
            _window.Show();
        }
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
        _overlay.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
