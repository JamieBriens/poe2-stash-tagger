namespace StashTagger.Core;

public interface IScreenSource
{
    /// <summary>The one screen read: the game client area, or null if it can't be captured.</summary>
    PixelImage? Capture();
}

public interface IClipboardSource
{
    /// <summary>The one clipboard read.</summary>
    string? ReadText();
}

public interface ICopySender { void SendCopy(); }

public interface IOverlayView
{
    /// <summary>Takes the overlay off the screen and returns once it is gone.</summary>
    void Remove();
    void Show(Scene? scene);
}

public interface IOneShot
{
    void Start(int milliseconds, Action elapsed);
    void Cancel();
}

public sealed record Tag(GridKind Grid, Rectangle Cells, Verdict Verdict, bool Red, ParsedItem Item, string Price = "", Worth? Worth = null)
{
    /// <summary>Where it is on screen, when no grid was found around the item.</summary>
    public RectangleF? At { get; init; }
}

/// <summary>
/// The app's behaviour. Screen and clipboard are only read as the direct result of a press:
/// Scan captures once; the first Tag on a tab captures once and copies once (ScanWithFirstItem); Tag away from the items is a scan; Tag on one sends one copy chord and reads the clipboard at most once.
/// </summary>
public sealed class Controller(
    IScreenSource screen, IClipboardSource clipboard, ICopySender copy, IOverlayView overlay,
    IOneShot timeout, Func<Size> clientSize, Settings settings, Func<FilterSet> filters,
    IOneShot? fade = null, IconMemory? icons = null, Func<string, bool>? hasTab = null, Func<Point>? mouse = null, Func<ITextReader?>? reader = null, Func<bool>? totals = null)
{
    private const string PopupWarning = "A popup is covering some slots.";

    private readonly List<Tag> _tags = [];
    private IReadOnlyList<GridScan>? _scan;
    private Size _size;
    private (Grid? Grid, Point Cell, PointF At)? _pending; // no grid: just where the mouse was
    private bool _noGrid; // the last picture had no grid to go by: the next press reads the item instead
    private Point? _unclearAt;
    private bool _unclear; // on the stash or inventory, but the picture shows neither the grid nor the highlight
    private (RectangleF Area, Size Slots)? _green; // the highlight, for an item in no known grid
    private Point? _copiedAt; // where the mouse was when the copy went out
    private Scene? _shown; // what of ours is on the screen
    private bool _lookingUp;
    private bool _withPrice; // the press being handled asked for a price
    private bool _atMarket; // the game's own market is open over everything: labels are kept but not shown
    private bool _stale; // the user has clicked since the last picture, so items may have moved
    private (GridKind Grid, Point Cell)? _refused; // the item here didn't fit: what is remembered of it may be wrong
    private string _status = "";
    private IReadOnlyList<Reward> _rewards = [];
    private string _total = "";
    private IReadOnlyList<Stack>? _counted;
    private const int RewardsStayMs = 30000; // walking away closes the panel, and nothing tells us so

    public StashMode Mode { get; private set; } = StashMode.Auto;
    public IReadOnlyList<Tag> Tags => _tags;
    /// <summary>What the last pictures showed.</summary>
    public IReadOnlyList<GridScan> Known => _scan ?? [];
    public bool Pending => _pending != null || _lookingUp;
    /// <summary>An item was read for a market search.</summary>
    public event Action<ParsedItem>? LookedUp;
    /// <summary>A press read something the currency exchange may trade: a gem, a rune, an orb.</summary>
    public event Action<ParsedItem>? Exchanged;
    /// <summary>An item was given a label by a press, and whether that press asked for its price too.</summary>
    public event Action<Tag, bool>? Labelled;
    public string Status => _status;
    /// <summary>The rewards of an expedition stone, while their values show.</summary>
    public IReadOnlyList<Reward> Rewards => _rewards;
    /// <summary>A press found the rewards of an expedition stone. Nothing is copied: their names were read from the picture.</summary>
    public event Action<IReadOnlyList<Reward>>? RewardsFound;

    public bool Shows(ParsedItem item) => _tags.Any(t => ReferenceEquals(t.Item, item));

    public string PriceOf(ParsedItem item) => _tags.Find(t => ReferenceEquals(t.Item, item))?.Price ?? "";

    /// <summary>Puts a price on the item's label, if it is still there.</summary>
    /// <param name="worth">What the price says it should be, whatever the filters said.</param>
    public void SetPrice(ParsedItem item, string price, Worth? worth = null)
    {
        var at = _tags.FindIndex(t => ReferenceEquals(t.Item, item));
        if (at < 0 || (_tags[at].Price == price && _tags[at].Worth == worth)) return;
        _tags[at] = _tags[at] with { Price = price, Worth = worth, Verdict = worth is { } w ? FilterEngine.Priced(item, filters(), w) : _tags[at].Verdict };
        Redraw(false);
    }

    /// <summary>What the exchange pays for an item just read, if its label is still there. Without a value, a label that was only for that goes.</summary>
    public void SetValue(ParsedItem item, string? shown, string status)
    {
        var at = _tags.FindIndex(t => ReferenceEquals(t.Item, item));
        if (at < 0) return;
        if (shown == null && _tags[at].Verdict == Verdict.Value) _tags.RemoveAt(at);
        else _tags[at] = _tags[at] with { Price = shown ?? "" };
        Say(status);
    }

    private bool HasExchange(ParsedItem item) => totals?.Invoke() == true && Exchanged != null && StashTabs.KindOf(item) is not (null or StashTabs.Keep);

    /// <summary>Puts values on the rewards, if it is still those that show.</summary>
    public void SetRewards(IReadOnlyList<Reward> found, IReadOnlyList<Reward> valued)
    {
        if (_rewards.Count == 0 || !_rewards.Select(r => (r.Name, r.At)).SequenceEqual(found.Select(r => (r.Name, r.At)))) return;
        _rewards = valued;
        Redraw(false);
    }

    /// <summary>What the currency tab is worth, while it shows.</summary>
    public string Total => _total;
    /// <summary>Values from poe.ninja show, which any key or click clears.</summary>
    public bool ShowsValues => _rewards.Count > 0 || _total.Length > 0;
    /// <summary>A press found the currency tab. Nothing is copied: the numbers were read from the picture.</summary>
    public event Action<IReadOnlyList<Stack>>? TabCounted;

    /// <summary>Puts the total under the tab, if it still shows.</summary>
    public void SetTotal(IReadOnlyList<Stack> counted, string total)
    {
        if (!ReferenceEquals(_counted, counted)) return;
        _total = total;
        Redraw(false);
    }

    /// <summary>A press on the currency tab is for all of it. On an item its popup hides others, so then it only says so.</summary>
    private bool FindTotal(PixelImage image, Point? cursor)
    {
        var size = new Size(image.Width, image.Height);
        if (totals?.Invoke() != true || cursor is not { } p || !CurrencyTab.IsOver(p, size) || CurrencyTab.Read(image) is not { } stacks) return false;
        (_size, _noGrid) = (size, false);
        if (stacks.Any(s => s.At.Contains(p)))
        {
            Say("Move the mouse off the currency and press again for the tab's total");
            return true;
        }
        (_counted, _total, _status) = (stacks, "Currency tab: ...", "");
        timeout.Start(RewardsStayMs, DropRewards);
        Redraw();
        TabCounted?.Invoke(stacks);
        return true;
    }

    private bool FindRewards(PixelImage image)
    {
        if (!RewardPanel.Likely(image) || reader?.Invoke() is not { } text || RewardPanel.Read(image, text) is not { Count: > 0 } found) return false;
        Forget(new Size(image.Width, image.Height));
        (_rewards, _noGrid, _status) = (found, false, "");
        timeout.Start(RewardsStayMs, DropRewards);
        Redraw();
        RewardsFound?.Invoke(found);
        return true;
    }

    /// <summary>A key or button went to the game. Walking, rolling or a skill closes a stone's rewards, and looking whether it did would take another picture.</summary>
    public void Leaving() => DropRewards();

    private void DropRewards()
    {
        if (!ShowsValues) return;
        (_rewards, _total, _counted) = ([], "", null);
        Redraw(false);
    }

    /// <summary>What is at a point, for the key hints. Only looks up what earlier presses found: reads nothing.</summary>
    public HintKind? Under(Point p)
    {
        if (_atMarket || _size != clientSize()) return null;
        foreach (var t in _tags)
            if (t.At?.Contains(p) == true) return Kind(t);
        foreach (var s in _scan ?? [])
        {
            if (s.Grid.CellAt(p) is not { } cell) continue;
            if (_tags.Find(t => t.At == null && t.Grid == s.Grid.Kind && t.Cells.Contains(cell)) is { } tag) return Kind(tag);
            // Since a click something may have been put there.
            return s.Cells[cell.X, cell.Y] == CellClass.Empty && !_stale ? null : HintKind.Item;
        }
        return null;
        static HintKind Kind(Tag t) => t.Verdict is Verdict.Stash or Verdict.Value ? HintKind.Stash : HintKind.Labelled;
    }

    /// <summary>The last item read, for trying filters on.</summary>
    public ParsedItem? LastItem { get; private set; }

    /// <summary>The filters changed: the items already labelled are judged again from the text read before.</summary>
    public void FiltersChanged()
    {
        for (var i = 0; i < _tags.Count; i++)
            if (FilterEngine.Evaluate(_tags[i].Item, filters()) is { } now) _tags[i] = _tags[i] with { Verdict = _tags[i].Worth is { } worth ? FilterEngine.Priced(_tags[i].Item, filters(), worth) : now.Verdict };
        Redraw();
    }

    public void Handle(TriggerAction action, Point cursor)
    {
        if (Pending) return;
        DropRewards();
        if (action != TriggerAction.LookUp) _atMarket = false; // back to the items, however the market was closed
        switch (action)
        {
            case TriggerAction.Tag or TriggerAction.TagAndPrice:
                _withPrice = action == TriggerAction.TagAndPrice;
                BeginTag(cursor);
                break;
            case TriggerAction.Scan: Scan(); break;
            case TriggerAction.LookUp: // one copy, wherever the item is; never reads the screen
                copy.SendCopy();
                _lookingUp = true;
                timeout.Start(settings.CopyTimeoutMs, TimedOut);
                break;
            case TriggerAction.Clear: Clear(); break;
            case TriggerAction.ToggleQuad: ToggleQuad(); break;
        }
    }

    /// <summary>A key that closes things in the game. With the market open, Escape closes only that and the rest are for typing.</summary>
    public void Closing(Keys key)
    {
        if (!_atMarket) Dismiss();
        else if (key == Keys.Escape)
        {
            _atMarket = false;
            _stale = true;
            Redraw();
        }
    }

    /// <summary>A click may have opened the stash, and the inventory with it: worth a picture only when nothing is known or labelled yet.</summary>
    public bool MayHaveOpened => !Pending && !_atMarket && _tags.Count == 0 && _scan?.Any(s => s.Grid.Kind == GridKind.Inventory) != true;

    /// <summary>
    /// The inventory key was pressed, and the panel has had time to open or close: one picture, to label the currency in it.
    /// The key also types a letter in the chat, so without an inventory there this does nothing one would notice.
    /// </summary>
    public void InventoryKey()
    {
        DropRewards();
        if (Pending || _atMarket || icons == null || hasTab == null || !StashTabs.Kinds.Any(hasTab)) return;
        if (Look() is not { } image) return;
        var found = ScanAnalyzer.Scan(image, settings.Detection(Mode)).Where(s => s.Grid.Detected).ToList();
        if (found.Find(s => s.Grid.Kind == GridKind.Inventory) is not { } now)
        {
            if (found.Count == 0 && (_tags.Count > 0 || _scan != null)) Dismiss(); // that closed it
            return;
        }
        var size = new Size(image.Width, image.Height);
        if (size == _size && _tags.Count > 0 && _scan?.FirstOrDefault(s => s.Grid.SameAs(now.Grid)) is { } before)
        {
            // Labels already there stay, and hide what is under them.
            var seen = before.Merge(now, _stale);
            _scan = _scan.Select(s => s == before ? seen : s).ToList();
            DropMisplaced(now);
        }
        else
        {
            _tags.Clear();
            (_size, _scan) = (size, found);
        }
        (_stale, _noGrid) = (false, false);
        if (StashKnown() is > 0 and var count) _status = $"{count} for your stash tabs";
        Redraw();
    }

    /// <summary>The stash was closed or its tab changed: nothing on screen is valid any more.</summary>
    public void Dismiss()
    {
        _atMarket = false;
        if (Pending) timeout.Cancel();
        _pending = null;
        _lookingUp = false;
        _noGrid = false;
        _scan = null;
        Clear();
    }

    /// <summary>A left click the game also gets. Only clicks on tabs and close buttons matter here.</summary>
    /// <param name="market">With Ctrl and Shift held: on an item, the game opens its market for it.</param>
    public void Clicked(Point p, bool market = false)
    {
        _noGrid = false;
        DropRewards(); // choosing a rune changes the list
        if (_tags.Count == 0 && _scan == null && _pending == null) return;
        if (_atMarket) return; // the click is on the market, not on what lies under it
        if (market)
        {
            _atMarket = true;
            Redraw();
            return;
        }
        _stale = true;
        var size = clientSize();
        var grids = Grids(size);
        if (grids.Any(g => InHeader(g, p, Geometry.Scale(size))))
        {
            Dismiss(); // clears only: never reads the screen
            return;
        }
        // In other windows a click off the items can be a reroll or another dealer, and there is no telling which.
        if (_tags.RemoveAll(t => t.At?.Contains(p) == true) > 0)
        {
            Redraw();
            return;
        }
        if (_scan?.Any(s => s.Grid.CellAt(p) != null) != true && (_tags.Any(t => t.Grid == GridKind.Window) || _scan?.Any(s => s.Grid.Kind == GridKind.Window) == true))
        {
            _tags.RemoveAll(t => t.Grid == GridKind.Window);
            _scan = _scan?.Where(s => s.Grid.Kind != GridKind.Window).ToList() is { Count: > 0 } rest ? rest : null;
            Redraw();
            return;
        }
        // Clicking an item picks it up, moves it or hands it to a vendor: its label has done its job.
        if (_tags.RemoveAll(t => grids.Any(g => g.Kind == t.Grid && g.CellAt(p) is { } c && t.Cells.Contains(c))) > 0) Redraw();
    }

    /// <summary>Above the stash grid (tabs, close button), or the inventory's title bar.</summary>
    private static bool InHeader(Grid grid, Point p, double scale) =>
        grid.Kind != GridKind.Window && p.X >= grid.X && p.X <= grid.X + grid.Width + 10 * scale && p.Y >= 0
        && p.Y < (grid.Kind == GridKind.Inventory ? grid.Y - 515 * scale : grid.Y);

    private void FadeStatus()
    {
        _status = "";
        Redraw();
    }

    /// <summary>The clipboard-changed notification. Ignored unless a tag is waiting for it.</summary>
    public void ClipboardChanged()
    {
        if (_lookingUp)
        {
            _lookingUp = false;
            timeout.Cancel();
            if (ItemParser.Parse(clipboard.ReadText()) is not { } found)
            {
                Say("No item there");
                return;
            }
            LastItem = found;
            Say($"Market: {found.Name}");
            LookedUp?.Invoke(found);
            return;
        }
        if (_pending is not { } pending) return;
        _pending = null;
        timeout.Cancel();
        Apply(pending.Grid, pending.Cell, pending.At, ItemParser.Parse(clipboard.ReadText()));
    }

    private const string NothingCopied = "The game didn't copy that item: press again";

    /// <summary>A line about an item whose label still shows.</summary>
    public void Tell(ParsedItem item, string text)
    {
        if (Shows(item)) Say(text);
    }

    private void Say(string status)
    {
        _status = status;
        Redraw();
    }

    private void TimedOut()
    {
        if (_lookingUp)
        {
            _lookingUp = false;
            Say("No item there");
            return;
        }
        if (_pending is not { } pending) return;
        _pending = null;
        Apply(pending.Grid, pending.Cell, pending.At, null);
    }

    private IReadOnlyList<Grid> Grids(Size size) =>
        _scan?.Select(s => s.Grid).ToList() ?? Geometry.Defaults(size, Mode);

    private static float NearMiss(Size size) => (float)(30 * Geometry.Scale(size));

    private void BeginTag(Point cursor)
    {
        var size = clientSize();
        if (size != _size) Forget(size);
        // Without a scan the tab could be normal or quad, anywhere: find out first, never colour on a guess.
        if (_scan == null)
        {
            ScanAndTag(cursor, size);
            return;
        }
        foreach (var grid in Grids(size))
        {
            if (grid.CellAt(cursor) is not { } cell) continue;
            if (settings.ScanWithFirstItem)
            {
                // The game paints the item under the mouse green, over its exact slots: one picture with each copy shows where it is.
                LookAgainAndTag(cursor, size, _stale || _scan.First(s => s.Grid == grid).Cells[cell.X, cell.Y] == CellClass.Empty || _refused == (grid.Kind, cell));
                return;
            }
            SendCopy();
            Await(cursor, size);
            return;
        }
        // Well away from the items the same button scans instead: still one press, one read.
        // A near miss does nothing, so a slip at the edge can't wipe the tags.
        if (!Grids(size).Any(g => RectangleF.Inflate(g.Bounds, NearMiss(size), NearMiss(size)).Contains(cursor))) ScanAndTag(cursor, size);
    }

    private void Apply(Grid? on, Point cell, PointF at, ParsedItem? item)
    {
        if (on is not { } grid)
        {
            ApplyLoose(at, item);
            return;
        }
        // Nothing to read where a window seemed to be: next time look again rather than read again.
        if (item == null && grid.Kind == GridKind.Window) _scan = _scan?.Where(s => s.Grid != grid).ToList() is { Count: > 0 } rest ? rest : null;
        // Nothing was copied, but the picture of this very press shows something there still: what an earlier press read will do.
        if (item == null && settings.ScanWithFirstItem && !_stale && grid.Kind != GridKind.Window && _scan?.FirstOrDefault(s => s.Grid == grid)?.Cells[cell.X, cell.Y] is not CellClass.Empty and not CellClass.Hidden
            && _tags.Find(t => t.Grid == grid.Kind && t.Cells.Contains(cell) && t.Verdict is not (Verdict.Stash or Verdict.Value)) is { } earlier)
        {
            _status = _withPrice ? $"Price for {earlier.Item.Name}, as it was read before" : NothingCopied;
            Redraw();
            if (_withPrice) Labelled?.Invoke(earlier, true);
            return;
        }
        // The same item again: it stays the same label, so a price found or still on its way isn't lost.
        var before = item == null ? null : _tags.Find(t => t.Grid == grid.Kind && t.Cells.Contains(cell) && t.Item.SameAs(item));
        if (before != null) item = before.Item;
        if (item != null && TryStash(grid, cell, item)) return;
        // Whatever was here is stale now.
        _tags.RemoveAll(t => t.Grid == grid.Kind && t.Cells.Contains(cell));
        var score = item == null ? null : FilterEngine.Evaluate(item, filters());
        if (item != null) LastItem = item;
        if (item != null && score == null && HasExchange(item))
        {
            // The same two slips as with gear: nothing there, or the mouse was on its way to the next slot.
            var empty = grid.Kind != GridKind.Window && !_stale && _scan?.FirstOrDefault(s => s.Grid == grid)?.Cells[cell.X, cell.Y] == CellClass.Empty;
            var gone = !empty && _copiedAt is { } then2 && grid.CellAt(then2) != cell;
            if (!empty && !gone) _tags.Add(new Tag(grid.Kind, new Rectangle(cell, new Size(1, 1)), Verdict.Value, false, item, before?.Price ?? "..."));
            _status = gone ? "The mouse moved on too soon: press again" : empty ? "That slot is empty: hover the item, then press" : $"Looking up {item.Name}";
            Redraw();
            if (!empty && !gone) Exchanged?.Invoke(item);
            return;
        }
        // The game copies whatever the mouse is on by then. Pressed just before reaching an item, that is the item next door.
        var nothing = score != null && grid.Kind != GridKind.Window && !_stale && _scan?.FirstOrDefault(s => s.Grid == grid) is { } seen && seen.Cells[cell.X, cell.Y] == CellClass.Empty;
        var left = score != null && !nothing && _copiedAt is { } then && grid.CellAt(then) is var there && there != cell
                   && (there is not { } now || _scan?.FirstOrDefault(s => s.Grid == grid) is not { } known || Footprint.Highlighted(known, cell)?.Contains(now) != true);
        var placed = score == null || !nothing && !left && Place(grid, _scan?.FirstOrDefault(s => s.Grid == grid), cell, at, item!, score.Verdict, before);
        if (placed && before != null && _tags.FindIndex(t => ReferenceEquals(t.Item, item)) is >= 0 and var again)
            _tags[again] = _tags[again] with
            {
                Price = before.Price, Worth = before.Worth, Verdict = before.Worth is { } worth ? FilterEngine.Priced(item!, filters(), worth) : _tags[again].Verdict,
            };
        _refused = placed ? null : (grid.Kind, cell);
        _status = left ? "The mouse moved on too soon: press again" : nothing ? "That slot is empty: hover the item, then press"
            : !placed ? $"{item!.Name} doesn't fit that slot: {(settings.ScanWithFirstItem ? "press again" : "scan again, off the items")}"
            : score != null ? $"{score.Verdict}: {item!.Name} ({score.Reason})"
            : item != null ? "Not gear: no tag"
            : _scan?.FirstOrDefault(s => s.Grid == grid)?.Cells[cell.X, cell.Y] is CellClass.Normal or CellClass.Hover ? NothingCopied : "No item there";
        Redraw();
        if (placed && item != null && _tags.Find(t => ReferenceEquals(t.Item, item)) is { } tag) Labelled?.Invoke(tag, _withPrice);
    }

    /// <summary>Currency in the inventory with a tab of its own: labelled, and its icon remembered for the next picture.</summary>
    private bool TryStash(Grid grid, Point cell, ParsedItem item)
    {
        if (grid.Kind != GridKind.Inventory || icons == null) return false;
        var scan = _scan?.FirstOrDefault(s => s.Grid == grid);
        var print = _stale || scan?.Cells[cell.X, cell.Y] is not (CellClass.Normal or CellClass.Hover) ? null : scan.Prints?[cell.X, cell.Y];
        if (StashTabs.KindOf(item) is not { } kind)
        {
            if (print != null && scan!.Stacks?[cell.X, cell.Y] is StackSign.Number or StackSign.Gem) icons.Learn(item.Name, StashTabs.Keep, print); // not one for a tab
            else if (print != null) icons.Forget(print);
            return false;
        }
        if (print != null) icons.Learn(item.Name, kind, print);
        if (kind == StashTabs.Keep || hasTab?.Invoke(kind) != true) return false;
        _tags.RemoveAll(t => t.Grid == grid.Kind && t.Cells.Contains(cell));
        _tags.Add(new Tag(grid.Kind, new Rectangle(cell, new Size(1, 1)), Verdict.Stash, false, item));
        _refused = null;
        if (HasExchange(item)) _tags[^1] = _tags[^1] with { Price = "..." };
        var more = StashKnown();
        _status = $"Stash: {item.Name} ({kind}){(more > 0 ? $", and {more} more" : "")}";
        Redraw();
        if (HasExchange(item)) Exchanged?.Invoke(item);
        return true;
    }

    /// <summary>Labels the currency in the last picture of the inventory: every stack, unless it is known to be of a kind without a tab. Takes no picture itself.</summary>
    private int StashKnown()
    {
        if (icons == null || hasTab == null || _scan?.FirstOrDefault(s => s.Grid.Kind == GridKind.Inventory) is not { Prints: { } prints } scan) return 0;
        var found = 0;
        for (var c = 0; c < scan.Grid.Cols; c++)
            for (var r = 0; r < scan.Grid.Rows; r++)
            {
                if (_stale || prints[c, r] is not { } print || scan.Cells[c, r] == CellClass.Hidden || _tags.Any(t => t.Grid == GridKind.Inventory && t.Cells.Contains(c, r))
                    ) continue;
                var icon = icons.Find(print);
                var sign = scan.Stacks?[c, r] ?? StackSign.None;
                if (icon == null ? sign == StackSign.None || !(sign == StackSign.Gem ? hasTab("Gems") : StashTabs.Kinds.Any(hasTab)) : icon.Kind == StashTabs.Keep || !hasTab(icon.Kind)) continue;
                _tags.Add(new Tag(GridKind.Inventory, new Rectangle(c, r, 1, 1), Verdict.Stash, false, new ParsedItem { Name = icon?.Name ?? StashTabs.Unread, ItemClass = "Stackable Currency", Rarity = "Currency" }));
                found++;
            }
        return found;
    }

    /// <summary>An item in a window whose slots couldn't be made out: the label goes where the mouse was.</summary>
    private void ApplyLoose(PointF at, ParsedItem? item)
    {
        var score = item == null ? null : FilterEngine.Evaluate(item, filters());
        if (item == null || score == null && !HasExchange(item))
        {
            _noGrid = false;
            if (_status.Length == 0 || item != null) _status = item != null ? "Not gear: no tag" : "No item there";
            Redraw();
            return;
        }
        LastItem = item;
        if (_unclear && settings.ScanWithFirstItem)
        {
            Say($"Couldn't see where {item.Name} is: press again");
            return;
        }
        var pitch = (float)Geometry.Pitch(GridKind.Stash, _size);
        var cells = Footprint.SizeOf(item.ItemClass, item.Base);
        var (w, h) = (cells.Width * pitch, cells.Height * pitch);
        var area = new RectangleF(at.X - w / 2, at.Y - h / 2, w, h);
        // The game's highlight is exact; only if there is none to be seen does it go around the mouse.
        if (_green is { } green && green.Area.Contains(at) && (green.Slots == cells || Footprint.SizesFor(item.ItemClass).Contains(green.Slots))) area = green.Area;
        var before = _tags.Find(t => t.At != null && t.Item.SameAs(item) && t.At.Value.Contains(at));
        // Only labels that are mostly covered by this one: without slots, neighbours can touch.
        _tags.RemoveAll(t => t.At is { } old && RectangleF.Intersect(old, area) is var both && both.Width * both.Height > old.Width * old.Height / 3);
        if (score == null)
        {
            _tags.Add(new Tag(GridKind.Window, default, Verdict.Value, false, item, before?.Price ?? "...") { At = before?.At ?? area });
            Say($"Looking up {item.Name}");
            Exchanged?.Invoke(item);
            return;
        }
        var tag = new Tag(GridKind.Window, default, score.Verdict, false, before?.Item ?? item) { At = before?.At ?? area };
        if (before?.Worth is { } worth) tag = tag with { Verdict = FilterEngine.Priced(item, filters(), worth) };
        _tags.Add(tag = tag with { Price = before?.Price ?? "", Worth = before?.Worth });
        _status = $"{score.Verdict}: {item.Name} ({score.Reason})";
        Redraw();
        Labelled?.Invoke(tag, _withPrice);
    }

    private bool Place(Grid grid, GridScan? scan, Point cell, PointF at, ParsedItem item, Verdict verdict, Tag? before)
    {
        // The same item pressed again: its own label hides part of it, so where it was stands unless the picture says otherwise.
        if (before != null && scan != null && settings.ScanWithFirstItem && Footprint.StillRight(scan, before.Cells))
        {
            _tags.Add(before with { Verdict = verdict });
            return true;
        }
        var taken = _tags.Where(t => t.Grid == grid.Kind).Select(t => t.Cells).ToList();
        var again = _refused == (grid.Kind, cell);
        // The game's own outline is never wrong. Only when it isn't the size this type has can the text be another item's,
        // and when pressing again says the same, it is the size that isn't known.
        var outline = scan == null ? null : Footprint.Highlighted(scan, cell);
        var outlineAt = outline;
        if (outline is { } o && !Footprint.Outlined(scan!, o)) outline = null; // some of it may be out of sight
        if (Footprint.Choose(grid, scan, cell, item.ItemClass, taken, at, item.Base, out var sure) is not { } area)
        {
            if (!again || outline is not { } own) return false;
            area = own;
        }
        else if (scan != null && !(sure && (outlineAt == area || Footprint.Lit(scan, area)))) // all of it green and the right size: nothing overrules that
        {
            if (Footprint.OnEmpty(scan, area) || !Footprint.Plausible(scan, area)) return false;
            // Rather no label than one on a guess: another press brings another picture. Without those, or if that didn't help, the guess has to do.
            if (settings.ScanWithFirstItem)
            {
                // Green on some other item: the picture was a moment behind the mouse, and there is nothing to go by.
                var elsewhere = outlineAt == null && scan.Cells.Cast<CellClass>().Contains(CellClass.Hover);
                if (elsewhere || !sure && (!again || outlineAt != null)) return false;
            }
        }
        var red = scan != null && Enumerable.Range(area.X, area.Width)
            .Any(c => Enumerable.Range(area.Y, area.Height).Any(r => scan.Red[c, r]));
        // Two items never share a slot, so anything this overlaps was placed wrongly.
        _tags.RemoveAll(t => t.Grid == grid.Kind && t.Cells.IntersectsWith(area));
        _tags.Add(new Tag(grid.Kind, area, verdict, red, item));
        return true;
    }

    /// <summary>
    /// The first press on a tab: one capture for the layout, then (if allowed in settings) the one copy for the
    /// item under the cursor. The copy goes out before the slow analysis, while the cursor is still on the item.
    /// </summary>
    private void ScanAndTag(Point cursor, Size size)
    {
        if (!settings.ScanWithFirstItem && _noGrid)
        {
            SendCopy();
            Await(cursor, size);
            return;
        }
        // Anywhere but the stash and inventory it may be a ritual reward or a dealer's item, so the copy goes out too;
        // with no item under the mouse the game simply ignores it.
        if (Scan(cursor, settings.ScanWithFirstItem ? SendCopy : null)) return;
        if (settings.ScanWithFirstItem) Await(cursor, size);
    }

    /// <summary>
    /// Like the first press: one capture, one copy. Pointing at the item makes the game highlight its exact shape.
    /// The labels stay up, so nothing blinks; they are taken out of the picture afterwards.
    /// </summary>
    /// <param name="search">Look for the grids again too, as things may have moved. Otherwise only the one pointed at is read.</param>
    private void LookAgainAndTag(Point cursor, Size size, bool search)
    {
        var image = Look(SendCopy);
        if (_rewards.Count > 0) return; // the stash was closed without a sign, and a stone's rewards are there now
        if (image == null) SendCopy();
        else if (!search)
        {
            var on = _scan!.First(s => s.Grid.CellAt(cursor) != null);
            var now = ScanAnalyzer.Analyze(image, on.Grid);
            _scan = _scan!.Select(s => s == on ? s.Merge(now) : s).ToList();
            DropMisplaced(now);
        }
        else
        {
            var items = _stale;
            _stale = false;
            var inWindow = _scan!.Any(s => s.Grid.Kind == GridKind.Window && s.Grid.CellAt(cursor) != null);
            var later = ScanAnalyzer.Scan(image, settings.Detection(Mode), inWindow ? cursor : null).Where(s => s.Grid.Detected)
                .Select(s => _scan!.FirstOrDefault(o => o.Grid.Kind == GridKind.Window && o.Grid.SameAs(s.Grid)) is { } o ? ScanAnalyzer.Analyze(image, o.Grid) : s)
                .ToList();
            bool Same(Grid a, Grid b) => a.SameAs(b);
            // The grid being pointed at is still in its place: anything else found is a mistake, and no reason to drop labels.
            var here = _scan!.FirstOrDefault(s => s.Grid.CellAt(cursor) != null)?.Grid;
            // Its lines can be too covered to be found again. With the highlight where the mouse is, it is certainly still there.
            var own = here == null ? null : ScanAnalyzer.Analyze(image, here);
            if (own != null && here!.CellAt(cursor) is { } under && !later.Any(l => Same(here, l.Grid)) && Footprint.Highlighted(own, under) != null)
            {
                later.RemoveAll(l => l.Grid.Kind == here.Kind || l.Grid.Kind != GridKind.Inventory && l.Grid.Bounds.IntersectsWith(here.Bounds));
                later.Add(own);
            }
            var moved = later.Any(l => !_scan!.Any(s => Same(s.Grid, l.Grid))) && !later.Any(l => here != null && Same(here, l.Grid));
            if (!moved && own != null && !later.Any(l => Same(here!, l.Grid))) later.Add(own);
            // A popup in the inventory never reaches the stash, so if that isn't there now it has been closed.
            if (!moved && here is { Kind: GridKind.Inventory }
                && _scan!.Where(s => s.Grid.Kind is GridKind.Stash or GridKind.Quad && !later.Any(l => Same(s.Grid, l.Grid))).ToList() is { Count: > 0 } closed)
            {
                _tags.RemoveAll(t => closed.Any(s => s.Grid.Kind == t.Grid));
                _scan = _scan!.Except(closed).ToList();
                Redraw();
            }
            if (moved)
            {
                MoveLabels(_scan!, later); // those that don't fit are of a different tab or layout: the old colours mean nothing
                Redraw();
            }
            _scan = moved ? later : _scan!.Select(s => later.FirstOrDefault(l => Same(s.Grid, l.Grid)) is { } l ? s.Merge(l, items) : s).ToList();
            foreach (var l in later) DropMisplaced(l);
        }
        Await(cursor, size);
    }

    /// <summary>
    /// A grid half under a popup is first taken for some other window, or not found at all. Once it is known better, labels
    /// that lie exactly on its slots move over to it.
    /// </summary>
    private void MoveLabels(IReadOnlyList<GridScan> before, IReadOnlyList<GridScan> now, IEnumerable<Tag>? from = null)
    {
        var tags = (from ?? _tags).ToList();
        _tags.Clear();
        foreach (var tag in tags)
        {
            var old = before.FirstOrDefault(s => s.Grid.Kind == tag.Grid)?.Grid;
            if (tag.At == null && old == null) continue;
            var at = tag.At ?? old!.CellRect(tag.Cells.X, tag.Cells.Y, tag.Cells.Width, tag.Cells.Height);
            foreach (var s in now)
            {
                if (tag.At == null && old!.Kind != GridKind.Window && s.Grid.Kind != GridKind.Window && old.Kind != s.Grid.Kind) continue;
                var p = s.Grid.Pitch;
                double x = (at.X - s.Grid.X) / p, y = (at.Y - s.Grid.Y) / p, w = at.Width / p, h = at.Height / p;
                bool Whole(double v) => Math.Abs(v - Math.Round(v)) < 0.15;
                var cells = new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
                if (!Whole(x) || !Whole(y) || !Whole(w) || !Whole(h) || cells is not { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } || cells.Right > s.Grid.Cols || cells.Bottom > s.Grid.Rows
                    || Footprint.OnNothing(s, cells)) continue;
                _tags.Add(tag with { Grid = s.Grid.Kind, Cells = cells, At = null });
                break;
            }
        }
    }

    /// <summary>The one picture, with our own labels taken out of it.</summary>
    /// <param name="captured">What to do as soon as it is taken, before the slow part.</param>
    private PixelImage? Look(Action? captured = null)
    {
        var (shown, image) = (_shown, screen.Capture());
        if (image == null) return null;
        if (captured != null && FindRewards(image)) return image;
        captured?.Invoke();
        return shown == null || shown.Size != new Size(image.Width, image.Height) ? image : OverlayRenderer.Undo(image, shown);
    }

    /// <summary>A label partly over empty slots is on nothing: its item has gone, or it was never right.</summary>
    private void DropMisplaced(GridScan now)
    {
        if (_tags.RemoveAll(t => t.At == null && t.Grid == now.Grid.Kind && Footprint.OnNothing(now, t.Cells)) > 0) Redraw(false);
    }

    private void SendCopy()
    {
        _copiedAt = mouse?.Invoke();
        copy.SendCopy();
    }

    /// <summary>The copy has been sent: remember where for.</summary>
    private void Await(Point cursor, Size size)
    {
        foreach (var grid in _scan?.Select(s => s.Grid) ?? []) // never the default places: those are only a guess
        {
            if (grid.CellAt(cursor) is not { } cell) continue;
            _pending = (grid, cell, grid.InCells(cursor));
            timeout.Start(settings.CopyTimeoutMs, TimedOut);
            return;
        }
        // On the stash or inventory without having found it: no label on a guess.
        if (_scan != null && Grids(size).Any(g => RectangleF.Inflate(g.Bounds, NearMiss(size), NearMiss(size)).Contains(cursor))) return;
        _pending = (null, default, cursor);
        timeout.Start(settings.CopyTimeoutMs, TimedOut);
    }

    /// <returns>True when the picture was all there was to it: rewards or the currency tab, and no item to copy.</returns>
    private bool Scan(Point? cursor = null, Action? captured = null)
    {
        _stale = false;
        var (before, labels) = (_scan, _tags.ToList());
        (_green, _unclear) = (null, false);
        _tags.Clear();
        _scan = null;
        overlay.Remove();
        _shown = null;
        var image = screen.Capture();
        if (image == null)
        {
            _status = "Scan failed: couldn't capture the game window";
        }
        else if (FindRewards(image)) return true;
        else if (FindTotal(image, cursor))
        {
            // The inventory beside it is as it was.
            (_scan, _stale) = (before?.Where(s => s.Grid.Kind == GridKind.Inventory).ToList() is { Count: > 0 } rest ? rest : null, true);
            if (_scan != null) _tags.AddRange(labels.Where(t => t.Grid == GridKind.Inventory));
            Redraw(false);
            return true;
        }
        else
        {
            captured?.Invoke();
            _size = new Size(image.Width, image.Height);
            // A grid that wasn't found is only a guess, so it isn't used unless the tab type was set by hand.
            var found = ScanAnalyzer.Scan(image, settings.Detection(Mode), cursor)
                .Where(s => s.Grid.Detected || Mode != StashMode.Auto).ToList();
            _scan = found.Count > 0 ? found : null;
            _noGrid = found.Count == 0;
            _status = Describe(found);
            // Going from the inventory to a window beside it, or from one of its items to the next, isn't starting again.
            if (found.Any(s => s.Grid.Kind == GridKind.Window) || found.Count == 0 && labels.All(t => t.At != null))
                _tags.AddRange(labels.Where(t => t.At != null ? found.Count == 0
                    : found.Any(s => s.Grid.Kind == t.Grid && before?.FirstOrDefault(b => b.Grid.Kind == t.Grid) is { } b && b.Grid.SameAs(s.Grid) && b.Grid.X == s.Grid.X && b.Grid.Y == s.Grid.Y)));
            if (cursor is { } p && !found.Any(s => s.Grid.Kind == GridKind.Window))
            {
                if (found.Any(s => s.Grid.CellAt(p) != null)) MoveLabels(before ?? [], found, labels); // pressed on an item, so this isn't to start again
                else
                {
                    _green = Highlight.Box(image, p, Geometry.Pitch(GridKind.Stash, _size));
                    _unclear = _green == null && found.Count > 0 && !(_unclearAt is { } last && Math.Abs(last.X - p.X) + Math.Abs(last.Y - p.Y) < Geometry.Pitch(GridKind.Stash, _size)) && Geometry.Defaults(_size, Mode).Any(g => g.Bounds.Contains(p));
                    _unclearAt = _unclear ? p : null; // a second press on the same spot settles for the mouse: some windows may have no highlight
                    foreach (var t in labels.Where(t => t.At != null && !_tags.Contains(t))) _tags.Add(t);
                }
            }
            if (StashKnown() is > 0 and var known) _status += $" {known} for your stash tabs.";
        }
        Redraw();
        return false;
    }

    private static string Describe(IReadOnlyList<GridScan> scan)
    {
        if (scan.Count == 0) return "No stash, inventory or other item window found. Hover an item and press again";
        if (scan.Any(s => s.Covered))
            return $"{PopupWarning} You can carry on, or click off the items to scan again";
        var names = scan.Select(s => $"{(s.Grid.Kind == GridKind.Window ? "item window" : s.Grid.Kind.ToString().ToLowerInvariant())} {s.Grid.Cols}x{s.Grid.Rows}"
                                     + (s.Grid.Detected ? "" : " (grid not found, using default position)"));
        return $"Scanned: {scan.Sum(s => s.Occupied)} slots in use. {string.Join(", ", names)}";
    }

    private void Clear()
    {
        _tags.Clear();
        (_rewards, _total, _counted) = ([], "", null);
        _status = "";
        Redraw();
    }

    private void ToggleQuad()
    {
        Mode = (StashMode)(((int)Mode + 1) % 3);
        _scan = null;
        _noGrid = false;
        _tags.Clear();
        _status = $"Stash grid: {Mode.ToString().ToLowerInvariant()}. Now scan again";
        Redraw();
    }

    private void Forget(Size size)
    {
        _size = size;
        _scan = null;
        _tags.Clear();
    }

    private void Redraw(bool news = true)
    {
        if (news) fade?.Cancel();
        if (news && _status.Length > 0) fade?.Start(settings.StatusMs * (_status.StartsWith(PopupWarning) ? 3 : 1), FadeStatus);
        var size = _scan != null ? _size : clientSize();
        var grids = Grids(size);
        var drawn = _tags
            .Select(t => (Tag: t, Grid: grids.FirstOrDefault(g => g.Kind == t.Grid)))
            .Where(x => x.Grid != null || x.Tag.At != null)
            .Select(x => new DrawnTag(x.Tag.At ?? x.Grid!.CellRect(x.Tag.Cells.X, x.Tag.Cells.Y, x.Tag.Cells.Width, x.Tag.Cells.Height), x.Tag.Verdict, x.Tag.Red, x.Tag.Price, x.Tag.Grid == GridKind.Window))
            .ToList();
        _shown = _atMarket || drawn.Count == 0 && !ShowsValues && _status.Length == 0 ? null : new Scene(size, drawn, _status, StatusAt(grids, size)) { Rewards = _rewards, Total = _total };
        overlay.Show(_shown);
    }

    /// <summary>Just below the stash grid.</summary>
    private static PointF StatusAt(IReadOnlyList<Grid> grids, Size size)
    {
        var grid = grids.FirstOrDefault(g => g.Kind != GridKind.Inventory) ?? Geometry.Default(GridKind.Stash, size);
        return new PointF((float)grid.X, (float)(grid.Y + grid.Height + 8 * Geometry.Scale(size)));
    }
}
