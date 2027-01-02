using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StashTagger.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Key = System.Windows.Input.Key;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace StashTagger.UI;

/// <summary>What a market search looks for and what it found.</summary>
public sealed class TradeWindow : ThemedWindow
{
    private static readonly (string Name, string Option)[] Sellers =
        [("Instant buyout", "securable"), ("Instant or in person", "available"), ("In person, online", "online"), ("Anyone", "any")];

    private readonly TradeOptions _options;
    private readonly Func<FilterSet> _filters;
    private readonly Action<TradeAsk> _ask;
    private readonly Action<string> _open;
    private readonly Action _save;
    private readonly StackPanel _body = new() { Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _sum;
    private readonly StackPanel _found = new();
    private readonly ScrollViewer _scroll = new();
    private TradeResult? _result;
    private int _asked;
    private bool _optionsOpen;
    private ParsedItem _item;
    private List<TradeStat> _stats = [];

    /// <param name="open">Opens a link in the browser.</param>
    public TradeWindow(ParsedItem item, TradeOptions options, Func<FilterSet> filters, Action<TradeAsk> ask, Action<string> open, Action save)
    {
        (_item, _options, _filters, _ask, _open, _save) = (item, options, filters, ask, open, save);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/StashTagger;component/ui/theme.xaml", UriKind.Relative) });
        (Title, Width, SizeToContent, MaxHeight) = ("StashTagger market search", 600, SizeToContent.Height, Math.Min(900, SystemParameters.WorkArea.Height - 40));
        (WindowStyle, AllowsTransparency, Background, ResizeMode) = (WindowStyle.None, true, Brushes.Transparent, ResizeMode.NoResize);
        (FontFamily, FontSize, UseLayoutRounding) = (new System.Windows.Media.FontFamily("Segoe UI"), 13.5, true);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
        var close = Push("✕", "Quiet", Close);
        DockPanel.SetDock(close, Dock.Right);
        top.Children.Add(close);
        top.Children.Add(Line(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Background = (Brush)FindResource("Accent") },
            new Border { Width = 11 }, Say("Market search", weight: FontWeights.Bold, size: 18)));
        top.MouseLeftButtonDown += (_, _) => DragMove();

        _sum = Say("", soft: true, size: 12.5);
        _sum.TextWrapping = TextWrapping.Wrap;
        var search = Push("Search", "Primary", Search);
        search.IsDefault = true;
        var site = Push("Open on the trade site", "Ghost", () => _open(_result?.Id is { } id ? Trade.Link(id, _options) : Trade.Link(_item, _stats, _options)));
        site.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(site, Dock.Right);
        buttons.Children.Add(site);
        buttons.Children.Add(search);
        var bottom = new StackPanel { Margin = new Thickness(0, 10, 10, 0) };
        bottom.Children.Add(_sum);
        bottom.Children.Add(buttons);

        var all = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        all.Children.Add(top);
        all.Children.Add(bottom);
        _scroll.Content = _body;
        all.Children.Add(_scroll);
        Content = new Border
        {
            Background = (Brush)FindResource("Back"), BorderBrush = Solid("#33407A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(20, 14, 10, 18), Child = all,
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        ShowItem(item);
    }

    public IReadOnlyList<TradeStat> Stats => _stats;

    public void OpenOptions()
    {
        _optionsOpen = true;
        ShowAll();
        _scroll.UpdateLayout();
        _scroll.ScrollToEnd();
    }

    public void ShowItem(ParsedItem item)
    {
        _item = item;
        _asked++; // an answer still on its way is for the item before
        _result = null;
        Report("");
        PickAgain();
    }

    public void Search()
    {
        var mine = ++_asked;
        _result = null;
        Report("Searching...");
        var (first, wider, _) = Trade.Queries(_item, _stats, _options);
        _ask(new TradeAsk
        {
            Query = first, Wider = wider, League = _options.League, Turn = 0,
            Wanted = () => mine == _asked,
            Waiting = time => Report($"Waiting {Math.Ceiling(time.TotalSeconds):0} s, to stay well under the site's limit."),
            Done = result =>
            {
                _result = result;
                if (result.Problem != null) Report(result.Problem);
                else if (result.Listings.Count == 0) Report("Nothing like it is for sale. Try Similar or Loose, or switch a stat off.");
                else Results(result);
            },
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _asked++;
        base.OnClosed(e);
    }

    private void Report(string text)
    {
        _found.Children.Clear();
        if (text.Length == 0) return;
        var line = Say(text, soft: true);
        line.TextWrapping = TextWrapping.Wrap;
        _found.Children.Add(line);
    }

    private void Results(TradeResult result)
    {
        _found.Children.Clear();
        _found.Children.Add(Say(result.Total > result.Listings.Count ? $"Cheapest {result.Listings.Count} of {(result.Total >= 10000 ? "a great many" : result.Total)}" : $"{result.Total} found", soft: true, size: 12));
        foreach (var listing in result.Listings)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0), ToolTip = listing.Name + "\n" + string.Join("\n", listing.Mods) };
            var price = Say(listing.Price, weight: FontWeights.SemiBold, trim: true);
            (price.Width, price.Foreground, price.ToolTip) = (96, Solid("#FFD166"), null);
            var age = Say(listing.Listed is { } at ? Ago(DateTimeOffset.UtcNow - at) : "", soft: true, size: 12);
            (age.Width, age.TextAlignment) = (52, TextAlignment.Right);
            var mods = Say(string.Join(", ", listing.Mods), size: 12, trim: true);
            mods.ToolTip = null;
            DockPanel.SetDock(age, Dock.Right);
            row.Children.Add(age);
            row.Children.Add(price);
            row.Children.Add(mods);
            _found.Children.Add(row);
        }
    }

    private static string Ago(TimeSpan t) => t.TotalMinutes < 60 ? $"{Math.Max(0, (int)t.TotalMinutes)} min" : t.TotalHours < 48 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalDays} d";

    private void PickAgain()
    {
        _stats = Trade.Stats(_item, _filters(), _options);
        ShowAll();
    }

    /// <summary>An option changed that moves the numbers but not which stats are picked.</summary>
    private void Ranges()
    {
        _save();
        Trade.SetRanges(_stats, _options);
        Dispatcher.BeginInvoke(ShowAll);
    }

    private void ShowAll()
    {
        _body.Children.Clear();
        var head = new StackPanel();
        head.Children.Add(Say(_item.Name, weight: FontWeights.SemiBold, size: 15, trim: true));
        head.Children.Add(Say(_item.Rarity == "Unique" ? $"Unique, {_item.Base}. Searched by name." : $"{_item.Rarity} {_item.ItemClass}, {_item.Base}", soft: true, size: 12.5, trim: true));
        _body.Children.Add(Panel(head));

        var modes = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (name, _, _, _, _, ownMods) in TradeOptions.Modes)
        {
            var chip = new ToggleButton { Style = (Style)FindResource("Chip"), Content = name, IsChecked = _options.Mode == name, Background = (Brush)FindResource("Accent") };
            chip.Click += (_, _) => 
            {
                var other = _options.OwnMods != ownMods;
                _options.Use(name);
                if (!other) { Ranges(); return; }
                _save();
                Dispatcher.BeginInvoke(PickAgain); // searched by other stats
            };
            modes.Children.Add(chip);
        }
        _body.Children.Add(modes);

        var list = new StackPanel();
        foreach (var stat in _stats) list.Children.Add(Row(stat));
        if (_stats.Count == 0) list.Children.Add(Say("No stats to search for, so this looks for the item itself.", soft: true));
        _body.Children.Add(Panel(list));
        _body.Children.Add(Panel(_found));
        var more = Push(_optionsOpen ? "Hide options" : "Options", "Quiet", () => { if (_optionsOpen) { _optionsOpen = false; ShowAll(); } else OpenOptions(); });
        more.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Children.Add(more);
        if (_optionsOpen) _body.Children.Add(Panel(Settings()));
        Sum();
    }

    private DockPanel Row(TradeStat stat)
    {
        var on = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = stat.Picked, Background = (Brush)FindResource("Hot"), Margin = new Thickness(0, 0, 12, 0) };
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(Say(stat.Name, trim: true));
        var note = stat.Worth > 0 ? "your filters look for this" : stat.Implicit ? "implicit" : null;
        if (note != null) name.Children.Add(Say(note, soft: true, size: 11.5));
        void Shade() => name.Opacity = stat.Picked ? 1 : 0.55;
        Shade();
        on.Click += (_, _) => { stat.Picked = on.IsChecked == true; Shade(); Sum(); };
        if (stat.Value is { } value)
        {
            var has = Say(value.ToString("0.#", CultureInfo.CurrentCulture), weight: FontWeights.SemiBold);
            (has.Width, has.TextAlignment, has.Foreground) = (52, TextAlignment.Right, Solid("#4FE08A"));
            has.ToolTip = "What this item has";
            var end = Line(has, new Border { Width = 12 }, Number(stat.Min, "min", v => stat.Min = v), Say("to", soft: true, margin: 8), Number(stat.Max, "max", v => stat.Max = v));
            DockPanel.SetDock(end, Dock.Right);
            row.Children.Add(end);
        }
        row.Children.Add(on);
        row.Children.Add(name);
        return row;
    }

    private StackPanel Settings()
    {
        var box = new StackPanel();
        var first = new WrapPanel();
        void Add(string label, UIElement control)
        {
            var field = Field(label, control);
            field.Margin = new Thickness(0, 0, 18, 10);
            first.Children.Add(field);
        }
        Add("Min, % of its roll", Number(_options.MinPercent, "80", v => { if (v is > 0 and <= 200) { _options.MinPercent = v.Value; Quietly(); } }));
        Add("Max, % (empty for none)", Number(_options.UseMax ? _options.MaxPercent : null, "none", v =>
        {
            if (v is <= 0 or > 1000) return;
            _options.UseMax = v != null;
            if (v != null) _options.MaxPercent = v.Value;
            Quietly();
        }));
        Add("Pick up to (other than Like the game)", Number(_options.MostStats, "4", v => { if (v is >= 1 and <= 12) { _options.MostStats = (int)v.Value; _save(); } }));
        box.Children.Add(first);

        var second = new WrapPanel();
        var league = new ComboBox { IsEditable = true, Width = 222, Text = _options.League, ItemsSource = new[] { new TradeOptions().League, "Standard", "Hardcore" }, ToolTip = "Exactly as the trade site names it" };
        NoWheel(league);
        league.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => { _options.League = league.Text; _save(); }));
        var sellers = Choice(Sellers.Select(x => (object)x.Name), Sellers.Where(x => x.Option == _options.Sellers).Select(x => x.Name).FirstOrDefault(Sellers[0].Name), 190,
            v => { _options.Sellers = Sellers.First(x => x.Name == (string)v).Option; _save(); });
        first = second;
        Add("League", league);
        Add("Sellers", sellers);
        box.Children.Add(second);

        string[] kinds = ["Only when I hold Alt", "Market and Check", "Every label"], values = ["off", "worth", "all"];
        box.Children.Add(Field("Look prices up", Line(Choice(kinds, kinds[Math.Max(0, Array.IndexOf(values, _options.AutoPrices))], 190,
            v => { _options.AutoPrices = values[Array.IndexOf(kinds, (string)v)]; _save(); }))));
        box.Children.Add(Toggle("Listings of the last 3 days first", _options.RecentFirst, v => { _options.RecentFirst = v; _save(); }));
        box.Children.Add(Toggle("Let the price decide the label", _options.PriceDecides, v => { _options.PriceDecides = v; _save(); }));
        var coins = TradeOptions.Coins;
        box.Children.Add(Field("Worth selling from (better currencies count too)", Line(
            Number(_options.MarketFrom, "1", v => { if (v > 0) { _options.MarketFrom = v.Value; _save(); } }), new Border { Width = 8 },
            Choice(coins.Select(c => (object)c.Name), coins.First(c => c.Id == _options.MarketCurrency).Name, 150,
                v => { _options.MarketCurrency = coins.First(c => c.Name == (string)v).Id; _save(); }))));
        box.Children.Add(Toggle("Add resistances together", _options.CombineResistances, v => { _options.CombineResistances = v; _save(); Dispatcher.BeginInvoke(PickAgain); }));
        box.Children.Add(Toggle("Search as soon as I Ctrl + click an item", _options.SearchAtOnce, v => { _options.SearchAtOnce = v; _save(); }));
        return box;
    }

    /// <summary>Typing a percentage: redraw only once the box is left, or it would lose the cursor.</summary>
    private void Quietly()
    {
        _save();
        Trade.SetRanges(_stats, _options);
        _stale = true;
    }

    private bool _stale;

    protected override void OnPreviewLostKeyboardFocus(System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        base.OnPreviewLostKeyboardFocus(e);
        if (!_stale) return;
        _stale = false;
        Dispatcher.BeginInvoke(ShowAll);
    }

    private UIElement Toggle(string text, bool value, Action<bool> changed)
    {
        var on = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = value, Background = (Brush)FindResource("Hot"), Margin = new Thickness(0, 0, 10, 0) };
        on.Click += (_, _) => changed(on.IsChecked == true);
        var line = Line(on, Say(text));
        line.Margin = new Thickness(0, 4, 0, 4);
        return line;
    }

    private void Sum()
    {
        var picked = _stats.Count(s => s.Picked);
        var mods = _stats.Count(s => s.Picked && s.Property == null);
        _sum.Text = picked == 0 ? $"No stats are picked, so this finds any {(_item.Rarity == "Unique" ? _item.Name : Trade.BaseName(_item) ?? "item of this kind")}."
            : _options.Loose && mods > 1 ? $"Finds items with at least {Trade.Needed(mods, _options)} of the {mods} picked mods" + (picked > mods ? ", and every picked total." : ".")
            : picked == 1 ? "Finds items with the picked stat." : $"Finds items with all {picked} picked stats.";
    }
}
