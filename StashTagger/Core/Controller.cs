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

public sealed record Tag(GridKind Grid, Rectangle Cells, Verdict Verdict, bool Red, ParsedItem Item, string Price = "", Worth? Worth = null);

/// <summary>
/// The app's behaviour. Screen and clipboard are only read as the direct result of a press:
/// Scan captures once; the first Tag on a tab captures once and copies once (ScanWithFirstItem); Tag away from the items is a scan; Tag on one sends one copy chord and reads the clipboard at most once.
/// </summary>
public sealed class Controller(
    IScreenSource screen, IClipboardSource clipboard, ICopySender copy, IOverlayView overlay,
    IOneShot timeout, Func<Size> clientSize, Settings settings, Func<FilterSet> filters,
    IOneShot? fade = null)
{
    private const string PopupWarning = "A popup is covering some slots.";

    private readonly List<Tag> _tags = [];
    private IReadOnlyList<GridScan>? _scan;
    private Size _size;
    private (Grid Grid, Point Cell, PointF At)? _pending;
    private bool _lookingUp;
    private bool _atMarket; // the game's own market is open over everything: labels are kept but not shown
    private bool _stale; // the user has clicked since the last picture, so items may have moved
    private (GridKind Grid, Point Cell)? _refused; // the item here didn't fit: what is remembered of it may be wrong
    private string _status = "";

    public StashMode Mode { get; private set; } = StashMode.Auto;
    public IReadOnlyList<Tag> Tags => _tags;
    public bool Pending => _pending != null || _lookingUp;
    /// <summary>An item was read for a market search.</summary>
    public event Action<ParsedItem>? LookedUp;
    /// <summary>An item was given a label by a press.</summary>
    public event Action<Tag>? Labelled;
    public string Status => _status;

    public bool Shows(ParsedItem item) => _tags.Any(t => ReferenceEquals(t.Item, item));

    /// <summary>Puts a price on the item's label, if it is still there.</summary>
    /// <param name="worth">What the price says it should be, whatever the filters said.</param>
    public void SetPrice(ParsedItem item, string price, Worth? worth = null)
    {
        var at = _tags.FindIndex(t => ReferenceEquals(t.Item, item));
        if (at < 0 || (_tags[at].Price == price && _tags[at].Worth == worth)) return;
        _tags[at] = _tags[at] with { Price = price, Worth = worth, Verdict = worth is { } w ? FilterEngine.Priced(item, filters(), w) : _tags[at].Verdict };
        Redraw(false);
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
        if (action != TriggerAction.LookUp) _atMarket = false; // back to the items, however the market was closed
        switch (action)
        {
            case TriggerAction.Tag: BeginTag(cursor); break;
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

    /// <summary>The stash was closed or its tab changed: nothing on screen is valid any more.</summary>
    public void Dismiss()
    {
        _atMarket = false;
        if (Pending) timeout.Cancel();
        _pending = null;
        _lookingUp = false;
        _scan = null;
        Clear();
    }

    /// <summary>A left click the game also gets. Only clicks on tabs and close buttons matter here.</summary>
    /// <param name="market">With Ctrl and Shift held: on an item, the game opens its market for it.</param>
    public void Clicked(Point p, bool market = false)
    {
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
        // Clicking an item picks it up, moves it or hands it to a vendor: its label has done its job.
        if (_tags.RemoveAll(t => grids.Any(g => g.Kind == t.Grid && g.CellAt(p) is { } c && t.Cells.Contains(c))) > 0) Redraw();
    }

    /// <summary>Above the stash grid (tabs, close button), or the inventory's title bar.</summary>
    private static bool InHeader(Grid grid, Point p, double scale) =>
        p.X >= grid.X && p.X <= grid.X + grid.Width + 10 * scale && p.Y >= 0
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
            if (settings.ScanWithFirstItem && _scan.First(s => s.Grid == grid) is var seen
                && (_stale || seen.Cells[cell.X, cell.Y] == CellClass.Empty || _refused == (grid.Kind, cell)
                    || seen is { Covered: true } && seen.HiddenNear(cell)))
            {
                LookAgainAndTag(cursor, size);
                return;
            }
            copy.SendCopy();
            Await(cursor, size);
            return;
        }
        // Well away from the items the same button scans instead: still one press, one read.
        // A near miss does nothing, so a slip at the edge can't wipe the tags.
        if (!Grids(size).Any(g => RectangleF.Inflate(g.Bounds, NearMiss(size), NearMiss(size)).Contains(cursor))) Scan();
    }

    private void Apply(Grid grid, Point cell, PointF at, ParsedItem? item)
    {
        // Whatever was here is stale now.
        _tags.RemoveAll(t => t.Grid == grid.Kind && t.Cells.Contains(cell));
        var score = item == null ? null : FilterEngine.Evaluate(item, filters());
        if (item != null) LastItem = item;
        var placed = score == null || Place(grid, _scan?.FirstOrDefault(s => s.Grid == grid), cell, at, item!, score.Verdict);
        _refused = placed ? null : (grid.Kind, cell);
        _status = !placed ? $"{item!.Name} doesn't fit that slot: {(settings.ScanWithFirstItem ? "click it again" : "scan again, off the items")}"
            : score != null ? $"{score.Verdict}: {item!.Name} ({score.Reason})"
            : item != null ? "Not gear: no tag"
            : "No item there";
        Redraw();
        if (placed && item != null && _tags.Find(t => ReferenceEquals(t.Item, item)) is { } tag) Labelled?.Invoke(tag);
    }

    private bool Place(Grid grid, GridScan? scan, Point cell, PointF at, ParsedItem item, Verdict verdict)
    {
        var taken = _tags.Where(t => t.Grid == grid.Kind).Select(t => t.Cells).ToList();
        if (Footprint.Choose(grid, scan, cell, item.ItemClass, taken, at, item.Base) is not { } area) return false;
        if (scan != null && !Footprint.Plausible(scan, area)) return false;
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
        var overItems = Geometry.Defaults(size, Mode).Any(g =>
            RectangleF.Inflate(g.Bounds, 0, (float)(45 * Geometry.Scale(size))).Contains(cursor));
        var both = settings.ScanWithFirstItem && overItems;
        Scan(both ? copy.SendCopy : null);
        if (both && _scan != null) Await(cursor, size);
    }

    /// <summary>
    /// The item may have been under a popup in the earlier picture. Like the first press: one capture, one copy.
    /// Pointing at the item now makes the game highlight its exact shape.
    /// </summary>
    private void LookAgainAndTag(Point cursor, Size size)
    {
        // The labels stay up, so nothing blinks: what they cover is known already. Only a label sitting on the very
        // slot in question, where nothing is known yet, has to go first.
        var inTheWay = _scan!.Any(s => s.Grid.CellAt(cursor) is { } c && s.Cells[c.X, c.Y] == CellClass.Hidden
                                       && _tags.Any(t => t.Grid == s.Grid.Kind && t.Cells.Contains(c)));
        if (inTheWay) overlay.Remove();
        var image = screen.Capture();
        copy.SendCopy();
        if (inTheWay) Redraw();
        if (image != null)
        {
            _stale = false;
            var later = ScanAnalyzer.Scan(image, settings.Detection(Mode)).Where(s => s.Grid.Detected)
                .Select(s => inTheWay ? s : s.Without(_tags.Where(t => t.Grid == s.Grid.Kind).Select(t => t.Cells))).ToList();
            bool Same(Grid a, Grid b) => a.Kind == b.Kind && Math.Abs(a.X - b.X) < a.Pitch / 8 && Math.Abs(a.Y - b.Y) < a.Pitch / 8;
            // The grid being pointed at is still in its place: anything else found is a mistake, and no reason to drop labels.
            var here = _scan!.FirstOrDefault(s => s.Grid.CellAt(cursor) != null)?.Grid;
            var moved = later.Any(l => !_scan!.Any(s => Same(s.Grid, l.Grid))) && !later.Any(l => here != null && Same(here, l.Grid));
            // A popup in the inventory never reaches the stash, so if that isn't there now it has been closed.
            if (!moved && here is { Kind: GridKind.Inventory }
                && _scan!.Where(s => s.Grid.Kind != GridKind.Inventory && !later.Any(l => Same(s.Grid, l.Grid))).ToList() is { Count: > 0 } closed)
            {
                _tags.RemoveAll(t => closed.Any(s => s.Grid.Kind == t.Grid));
                _scan = _scan!.Except(closed).ToList();
                Redraw();
            }
            if (moved)
            {
                _tags.Clear(); // a different tab or layout: the old colours mean nothing
                Redraw();
            }
            _scan = moved ? later : _scan!.Select(s => later.FirstOrDefault(l => Same(s.Grid, l.Grid)) is { } l ? s.Merge(l) : s).ToList();
        }
        Await(cursor, size);
    }

    /// <summary>The copy has been sent: remember where for.</summary>
    private void Await(Point cursor, Size size)
    {
        foreach (var grid in Grids(size))
        {
            if (grid.CellAt(cursor) is not { } cell) continue;
            _pending = (grid, cell, grid.InCells(cursor));
            timeout.Start(settings.CopyTimeoutMs, TimedOut);
            return;
        }
    }

    private void Scan(Action? captured = null)
    {
        _stale = false;
        _tags.Clear();
        _scan = null;
        overlay.Remove();
        var image = screen.Capture();
        if (image == null)
        {
            _status = "Scan failed: couldn't capture the game window";
        }
        else
        {
            captured?.Invoke();
            _size = new Size(image.Width, image.Height);
            // A grid that wasn't found is only a guess, so it isn't used unless the tab type was set by hand.
            var found = ScanAnalyzer.Scan(image, settings.Detection(Mode))
                .Where(s => s.Grid.Detected || Mode != StashMode.Auto).ToList();
            _scan = found.Count > 0 ? found : null;
            _status = Describe(found);
        }
        Redraw();
    }

    private static string Describe(IReadOnlyList<GridScan> scan)
    {
        if (scan.Count == 0) return "No stash or inventory found. Click again, off the items";
        if (scan.Any(s => s.Covered))
            return $"{PopupWarning} You can carry on, or click off the items to scan again";
        var names = scan.Select(s => $"{s.Grid.Kind.ToString().ToLowerInvariant()} {s.Grid.Cols}x{s.Grid.Rows}"
                                     + (s.Grid.Detected ? "" : " (grid not found, using default position)"));
        return $"Scanned: {scan.Sum(s => s.Occupied)} slots in use. {string.Join(", ", names)}";
    }

    private void Clear()
    {
        _tags.Clear();
        _status = "";
        Redraw();
    }

    private void ToggleQuad()
    {
        Mode = (StashMode)(((int)Mode + 1) % 3);
        _scan = null;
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
            .Where(x => x.Grid != null)
            .Select(x => new DrawnTag(x.Grid!.CellRect(x.Tag.Cells.X, x.Tag.Cells.Y, x.Tag.Cells.Width, x.Tag.Cells.Height), x.Tag.Verdict, x.Tag.Red, x.Tag.Price))
            .ToList();
        overlay.Show(_atMarket || drawn.Count == 0 && _status.Length == 0 ? null : new Scene(size, drawn, _status, StatusAt(grids, size)));
    }

    /// <summary>Just below the stash grid.</summary>
    private static PointF StatusAt(IReadOnlyList<Grid> grids, Size size)
    {
        var grid = grids.FirstOrDefault(g => g.Kind != GridKind.Inventory) ?? Geometry.Default(GridKind.Stash, size);
        return new PointF((float)grid.X, (float)(grid.Y + grid.Height + 8 * Geometry.Scale(size)));
    }
}
