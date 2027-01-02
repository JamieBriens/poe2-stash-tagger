using System.Drawing.Drawing2D;
using Xunit.Abstractions;

namespace StashTagger.Tests;

/// <summary>
/// The whole way from a press to a label, on real pictures, with the game played by a stand-in: it paints the item under
/// the mouse green, puts its popup and key hints up, has our labels in the picture, and can be a frame behind the mouse.
/// </summary>
public partial class PlacementTests(ITestOutputHelper output)
{
    private sealed class Game : IScreenSource, IClipboardSource, ICopySender, IOverlayView, IOneShot
    {
        private readonly PixelImage _base;
        private readonly Grid _grid;
        private readonly Random _random;
        public readonly List<TestData.Item> Items;
        public Point Mouse, Seen; // where the mouse is, and where the picture on screen still has it
        public Size Size => new(_base.Width, _base.Height);
        public Scene? Shown => _scene;
        public Point? MovesTo; // the mouse has moved on by the time the copy goes out
        private Scene? _scene;
        private bool _copied;
        public int Captures, Removes;

        public Game(string picture, GridKind kind, IEnumerable<TestData.Item> items, Random random)
        {
            (_base, _random, Items) = (TestData.Image(picture), random, items.ToList());
            _grid = GridDetector.Detect(_base).First(g => g.Kind == kind);
        }

        public Point Within(TestData.Item i)
        {
            var r = _grid.CellRect(i.Col, i.Row, i.W, i.H);
            return new Point((int)(r.X + 3 + _random.NextDouble() * (r.Width - 6)), (int)(r.Y + 3 + _random.NextDouble() * (r.Height - 6)));
        }

        public Point Cell(Point p) => _grid.CellAt(p) ?? new Point(-1, -1);
        private TestData.Item? On(Point p) => Items.Find(i => i.Rect.Contains(Cell(p)));
        public static string NameOf(TestData.Item i) => $"Item {i.Col} {i.Row}";

        public PixelImage? Capture()
        {
            Captures++;
            if (MovesTo is { } next) (Mouse, MovesTo) = (next, null);
            using var bitmap = new Bitmap(_base.Width, _base.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var pixels = (int[])_base.Pixels.Clone();
            var data = new PixelImage(_base.Width, _base.Height, pixels);
            void Each(RectangleF r, Func<(int R, int G, int B), Color> f)
            {
                for (var y = Math.Max(0, (int)r.Top); y < Math.Min(data.Height, (int)r.Bottom); y++)
                    for (var x = Math.Max(0, (int)r.Left); x < Math.Min(data.Width, (int)r.Right); x++)
                        pixels[y * data.Width + x] = f(data.Rgb(x, y)).ToArgb();
            }
            if (On(Seen) is { } hovered)
            {
                var at = _grid.CellRect(hovered.Col, hovered.Row, hovered.W, hovered.H);
                Each(at, p => p.R <= 12 && p.G <= 12 && p.B is >= 19 and <= 40 || p.R is >= 30 and <= 55 && p.G <= 13 && p.B <= 13 ? Color.FromArgb(3, 29, 2) : Color.FromArgb(p.R, p.G, p.B));
                int height = 160 + _random.Next(260), width = 420 + _random.Next(260);
                var left = Math.Clamp(at.X + at.Width / 2 - width / 2, 0, data.Width - width);
                var popup = at.Top >= height ? new RectangleF(left, at.Top - height, width, height) : new RectangleF(Math.Min(at.Right, data.Width - width), 0, width, height);
                Each(popup, p => Color.FromArgb(p.R / 8, p.G / 8, p.B / 8));
                using var words = new Bitmap(width, height);
                using (var g = Graphics.FromImage(words))
                using (var font = new Font("Segoe UI", 15, FontStyle.Regular, GraphicsUnit.Pixel))
                    for (var y = 10; y < height - 20; y += 23) g.DrawString("+40% TO COLD RESISTANCE AND THORNS"[..(12 + _random.Next(20))], font, Brushes.LightSteelBlue, width / 2 - 110, y);
                Paste(words, (int)popup.X, (int)popup.Y);
                using var keys = new Bitmap(160, 80);
                using (var g = Graphics.FromImage(keys))
                using (var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
                    for (var y = 0; y < 3; y++) g.DrawString("SHIFT  PRICE CHECK", font, Brushes.Tan, 2, 2 + y * 23);
                Paste(keys, Seen.X + 62, Seen.Y + 20);
            }
            if (_scene is { Tags.Count: > 0 } scene)
            {
                using var ours = OverlayRenderer.Render(scene);
                foreach (var tag in scene.Tags) Paste(ours, 0, 0, tag.Area);
            }
            return data;

            void Paste(Bitmap from, int left, int top, RectangleF? only = null)
            {
                var source = PixelImage.FromBitmap(from);
                var area = only is { } o ? Rectangle.Round(o) : new Rectangle(0, 0, from.Width, from.Height);
                for (var y = area.Top; y < area.Bottom; y++)
                    for (var x = area.Left; x < area.Right; x++)
                    {
                        if (x < 0 || y < 0 || x >= from.Width || y >= from.Height || x + left < 0 || x + left >= data.Width || y + top < 0 || y + top >= data.Height) continue;
                        var c = Color.FromArgb(source.Pixels[y * source.Width + x]);
                        if (c.A == 0) continue;
                        var (r, g, b) = data.Rgb(x + left, y + top);
                        int Mix(int over, int under) => (over * c.A + under * (255 - c.A)) / 255;
                        pixels[(y + top) * data.Width + x + left] = Color.FromArgb(Mix(c.R, r), Mix(c.G, g), Mix(c.B, b)).ToArgb();
                    }
            }
        }

        public void SendCopy() => _copied = true;
        public string? ReadText() => On(Mouse) is { } i ? $"Item Class: {i.Class}\nRarity: Rare\n{NameOf(i)}\nNo Such Base\n--------\nItem Level: 80\n--------\n+20 to Stun Threshold\n" : null;
        public void Remove() { Removes++; _scene = null; }
        public void Show(Scene? scene) => _scene = scene;
        public void Start(int milliseconds, Action elapsed) { }
        public void Cancel() { }

        /// <summary>One press of the side button, and the game's answer to the copy.</summary>
        public void Press(Controller app)
        {
            _copied = false;
            app.Handle(TriggerAction.Tag, Mouse);
            if (_copied) app.ClipboardChanged();
            Seen = Mouse;
        }

        public bool On(Point p, TestData.Item i) => i.Rect.Contains(Cell(p));
        public RectangleF On(TestData.Item i) => _grid.CellRect(i.Col, i.Row, i.W, i.H);

        /// <summary>Takes an item out of the picture, as when it is moved to the stash.</summary>
        public void Take(TestData.Item item, Point emptySlot)
        {
            Items.Remove(item);
            var from = _grid.CellRect(emptySlot.X, emptySlot.Y);
            for (var c = item.Col; c < item.Col + item.W; c++)
                for (var r = item.Row; r < item.Row + item.H; r++)
                {
                    var to = _grid.CellRect(c, r);
                    for (var y = 0; y <= (int)from.Height; y++)
                        for (var x = 0; x <= (int)from.Width; x++)
                            _base.Pixels[((int)to.Y + y) * _base.Width + (int)to.X + x] = _base.Pixels[((int)from.Y + y) * _base.Width + (int)from.X + x];
                }
        }
    }

    private static string Cells(Controller app) => string.Concat(app.Known.SelectMany(s => Enumerable.Range(0, s.Grid.Rows)
        .Select(r => "\n    " + string.Concat(Enumerable.Range(0, s.Grid.Cols).Select(c => ".nr?#"[(int)s.Cells[c, r]])))));

    private static TestData.Item I(int c, int r, int w, int h, string kind) => new(c, r, w, h, kind, false);

    private static readonly TestData.Item[] Inventory =
    [
        I(0, 1, 2, 3, "Sceptres"), I(2, 1, 2, 4, "Quarterstaves"), I(4, 1, 2, 2, "Boots"), I(6, 0, 2, 3, "One Hand Swords"), I(8, 0, 2, 4, "Crossbows"),
    ];

    private static readonly TestData.Item[] Merchant =
    [
        I(0, 3, 2, 2, "Bucklers"), I(2, 3, 2, 2, "Helmets"), I(0, 5, 2, 3, "Body Armours"), I(2, 5, 2, 3, "Sceptres"), I(6, 0, 2, 2, "Helmets"),
        I(8, 0, 2, 2, "Helmets"), I(10, 0, 2, 4, "Quarterstaves"), I(4, 2, 2, 3, "Body Armours"), I(6, 2, 2, 3, "Body Armours"), I(8, 2, 2, 3, "One Hand Maces"),
        I(10, 4, 2, 2, "Bucklers"), I(4, 5, 2, 3, "Sceptres"), I(6, 5, 1, 3, "Daggers"), I(7, 5, 1, 3, "Daggers"), I(8, 5, 1, 4, "Staves"), I(9, 5, 1, 3, "Daggers"),
        I(10, 6, 2, 4, "Two Hand Swords"), I(0, 8, 2, 2, "Boots"), I(2, 8, 2, 2, "Helmets"), I(4, 8, 2, 2, "Gloves"), I(0, 10, 1, 1, "Rings"), I(5, 11, 1, 1, "Rings"),
    ];

    [PictureTheory]
    [InlineData("inventory.png", 20)]
    [InlineData("merchant.png", 12)]
    [InlineData("1.png", 6)]
    [InlineData("1_1440.png", 3)]
    public void ALabelIsOnItsItemOrNotThereAtAll(string picture, int sessions)
    {
        var (presses, wrong, refused, blinks, captures) = (0, new List<string>(), 0, 0, 0);
        var refusals = new List<string>();
        var kind = picture == "inventory.png" ? GridKind.Inventory : GridKind.Stash;
        for (var session = 0; session < sessions; session++)
        {
            var random = new Random(session + int.Parse(Environment.GetEnvironmentVariable("SEEDS") ?? "0"));
            var game = new Game(picture, kind, picture switch { "inventory.png" => Inventory, "merchant.png" => Merchant, _ => TestData.Truth }, random);
            var app = new Controller(game, game, game, game, game, () => game.Size, new Settings { ScanWithFirstItem = true }, () => TestData.Plain,
                null, new IconMemory(null, _ => { }), _ => true, () => game.Mouse);
            var log = new List<string>();
            var labelled = new HashSet<string>();
            TestData.Item Any() => game.Items[random.Next(game.Items.Count)];
            game.Mouse = game.Seen = game.Within(Any());
            if (kind == GridKind.Inventory && session % 2 == 0) { app.InventoryKey(); log.Add("I"); }
            for (var step = 0; step < (kind == GridKind.Inventory ? 9 : 14); step++)
            {
                if (kind == GridKind.Inventory && game.Items.Count > 2 && random.Next(7) == 0)
                {
                    var gone = Any();
                    game.Mouse = game.Seen = game.Within(gone);
                    app.Clicked(game.Mouse);
                    game.Take(gone, new Point(7, 4));
                    labelled.Remove(Game.NameOf(gone));
                    log.Add($"took {gone.Rect}");
                    continue;
                }
                var item = Any();
                game.Mouse = game.Within(item);
                if (random.Next(6) != 0) game.Seen = game.Mouse; // else the picture is still of the item before
                var late = game.Cell(game.Seen) is var old && !item.Rect.Contains(old);
                log.Add($"{item.Class} {game.Cell(game.Mouse)}{(late ? " late" : "")}");
                if (random.Next(10) == 0) { game.MovesTo = game.Within(Any()); log[^1] += " and on"; }
                game.Press(app);
                presses++;
                if (!late && game.On(game.Mouse, item) && !app.Tags.Any(t => t.Item.Name == Game.NameOf(item))) { refused++; refusals.Add($"session {session}: {string.Join(" > ", log.TakeLast(3))}: {app.Status}{Cells(app)}"); }
                foreach (var t in app.Tags.Where(t => t.Item.Name.StartsWith("Item ")))
                    if (game.Items.Find(i => Game.NameOf(i) == t.Item.Name) is not { } real || game.Shown!.Tags[app.Tags.ToList().IndexOf(t)].Area is var at && (Math.Abs(at.X - game.On(real).X) > 4 || Math.Abs(at.Y - game.On(real).Y) > 4
                            || Math.Abs(at.Width - game.On(real).Width) > 4 || Math.Abs(at.Height - game.On(real).Height) > 4))
                    {
                        wrong.Add($"session {session}: {t.Item.Name} {t.Item.ItemClass} at {t.Grid} {t.Cells} after {string.Join(" > ", log.TakeLast(4))}{Cells(app)}");
                        break;
                    }
                // A press that is refused takes away what was there; nothing else may lose its label.
                if (labelled.FirstOrDefault(n => n != Game.NameOf(item) && !app.Tags.Any(t => t.Item.Name == n)) is { } lost) wrong.Add($"session {session}: {lost} lost its label after {string.Join(" > ", log.TakeLast(3))}{Cells(app)}");
                labelled = app.Tags.Select(t => t.Item.Name).Where(n => n.StartsWith("Item ")).ToHashSet();
                if (wrong.Count > 0 && wrong[^1].StartsWith($"session {session}:")) break; // what follows a wrong label proves nothing
            }
            (blinks, captures) = (blinks + game.Removes, captures + game.Captures);
        }
        output.WriteLine($"{picture}: {presses} presses, {wrong.Count} sessions of {sessions} with a wrong label, {refused} without one, {blinks} blinks, {captures} pictures");
        Assert.True(wrong.Count == 0 && refused <= presses / 50, $"{presses} presses, {wrong.Count}/{sessions} sessions went wrong, {refused} refused, {blinks} blinks, {captures} pictures\n" + string.Join("\n", wrong.Concat(refusals)));
    }
}
