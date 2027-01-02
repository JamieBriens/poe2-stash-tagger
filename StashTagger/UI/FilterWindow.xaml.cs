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

/// <summary>View and edit filter sets. Changes save themselves and apply at once.</summary>
public sealed partial class FilterWindow : ThemedWindow
{
    /// <summary>The version at the top, and which kind to get. Choosing is passed on at once.</summary>
    public void ShowUpdates(string version, bool tests, Action<bool> choose, Action check)
    {
        VersionText.Text = version;
        VersionBox.ItemsSource = new[] { "Release versions", "Test versions" };
        VersionBox.SelectedIndex = tests ? 1 : 0;
        VersionBox.SelectionChanged += (_, _) => choose(VersionBox.SelectedIndex == 1);
        UpdateButton.Click += (_, _) => check();
        UpdatePanel.Visibility = Visibility.Visible;
    }

    private static readonly string[] Matches = ["all of these", "at least", "none of these"];

    private static readonly string[] CraftOn = ["nothing", "white items only", "white and blue items", "any rarity"]; // as CraftLimit

    private readonly FilterStore _store;
    private readonly Func<ParsedItem?> _lastItem;
    private readonly Action _changed;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly List<(StatFilter Stat, TextBlock Shown)> _rolled = [];
    private readonly StackPanel _result = new();
    private FilterSet _set;
    private FilterSet? _unsaved;
    private Verdict _action = Verdict.Market;
    private bool _loading;

    public FilterWindow(FilterStore store, Func<ParsedItem?> lastItem, Action changed, FilterSet? view = null)
    {
        (_store, _lastItem, _changed, _set) = (store, lastItem, changed, view ?? store.Active);
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        OtherwiseBox.ItemsSource = FilterEngine.Order;

        CloseButton.Click += (_, _) => Close();
        UseButton.Click += (_, _) => { Try(() => _store.Use(_set)); _changed(); ShowSets(); };
        DuplicateButton.Click += (_, _) => DuplicateSet();
        RenameButton.Click += (_, _) => Rename();
        DeleteButton.Click += (_, _) => DeleteSet();
        ImportButton.Click += (_, _) => Import();
        ExportButton.Click += (_, _) => Export();
        AddButton.Click += (_, _) => Insert(new Filter { Name = "New filter", Action = _action, StatGroups = [new StatGroup { Stats = [new StatFilter()] }] });
        CopyButton.Click += (_, _) => CopyFilter();
        RemoveButton.Click += (_, _) => RemoveFilter();
        SetList.SelectionChanged += (_, _) =>
        {
            if (_loading || SetList.SelectedIndex < 0) return;
            Flush();
            _set = _store.Sets[SetList.SelectedIndex];
            ShowSet();
        };
        FilterList.SelectionChanged += (_, e) => { if (!_loading && e.Source == FilterList) ShowEditor(); };
        OtherwiseBox.SelectionChanged += (_, _) =>
        {
            if (_loading || OtherwiseBox.SelectedItem is not Verdict v) return;
            _set.Otherwise = v;
            Edited();
        };
        CraftBox.ItemsSource = CraftOn;
        CraftBox.SelectedIndex = (int)_store.CraftUpTo;
        CraftBox.SelectionChanged += (_, _) =>
        {
            Try(() => _store.CraftOn((CraftLimit)CraftBox.SelectedIndex));
            _changed();
            ShowResult();
        };
        _save.Tick += (_, _) => Flush();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closing += (_, _) => Flush();
        ShowSets();
    }

    public FilterSet Viewed => _set;

    /// <summary>Another item was read while the window was open.</summary>
    public void ItemChanged() => ShowResult();


    // ---- sets

    private void ShowSets()
    {
        _loading = true;
        SetList.Items.Clear();
        foreach (var s in _store.Sets)
        {
            var text = new StackPanel();
            text.Children.Add(Say(s.Name, weight: FontWeights.SemiBold, trim: true));
            text.Children.Add(Say((s.BuiltIn ? "Built in, " : "") + $"{s.Filters.Count} filters", soft: true, size: 12));
            var row = new DockPanel();
            if (s == _store.Active)
            {
                var pill = Pill("Active", (Brush)FindResource("Accent"));
                DockPanel.SetDock(pill, Dock.Right);
                row.Children.Add(pill);
            }
            row.Children.Add(text);
            SetList.Items.Add(new ListBoxItem { Content = row });
        }
        SetList.SelectedIndex = _store.Sets.ToList().IndexOf(_set);
        _loading = false;
        ShowSet();
    }

    private void ShowSet()
    {
        UseButton.IsEnabled = _set != _store.Active;
        UseButton.Content = _set == _store.Active ? "In use" : "Use this set";
        RenameButton.IsEnabled = DeleteButton.IsEnabled = AddButton.IsEnabled = OtherwiseBox.IsEnabled = !_set.BuiltIn;
        _loading = true;
        OtherwiseBox.SelectedItem = _set.Otherwise;
        _loading = false;
        ShowFilters(0);
    }

    /// <summary>Copies the viewed set and switches to the copy, ready to change.</summary>
    public void DuplicateSet()
    {
        var (action, at) = (_action, FilterList.SelectedIndex);
        Try(() =>
        {
            Flush();
            var wasActive = _set == _store.Active;
            _set = _store.Duplicate(_set);
            if (wasActive) _store.Use(_set);
            _changed();
        });
        ShowSets();
        Show(action, at); // stay on the filter that was being looked at
    }

    public void Show(Verdict action, int filter)
    {
        _action = action;
        ShowFilters(filter);
    }

    private void Rename()
    {
        if (Ask("Rename filter set", null, "Rename", _set.Name) is not { } name) return;
        Try(() => _store.Rename(_set, name));
        ShowSets();
    }

    private void DeleteSet()
    {
        if (Ask("Delete filter set", $"\"{_set.Name}\" goes to the Recycle Bin.", "Delete") == null) return;
        Try(() =>
        {
            Flush();
            _store.Delete(_set);
            _set = _store.Active;
            _changed();
        });
        ShowSets();
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Filter sets (*.json)|*.json", Title = "Import a filter set" };
        if (dialog.ShowDialog(this) != true) return;
        Try(() =>
        {
            Flush();
            _set = _store.Import(dialog.FileName);
        });
        ShowSets();
    }

    private void Export()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Filter sets (*.json)|*.json", Title = "Export this filter set", FileName = FilterStore.SafeName(_set.Name) + ".json",
        };
        if (dialog.ShowDialog(this) == true) Try(() => File.WriteAllText(dialog.FileName, _set.ToJson()));
    }

    // ---- filters

    private List<Filter> Listed => _set.Filters.Where(f => f.Action == _action).ToList();
    private Filter? Selected => FilterList.SelectedIndex >= 0 ? Listed[FilterList.SelectedIndex] : null;

    private void ShowFilters(int select)
    {
        _loading = true;
        Tabs.Children.Clear();
        foreach (var action in FilterEngine.Order)
        {
            var tab = new ToggleButton
            {
                Style = (Style)FindResource("Chip"), Background = Paint(action), IsChecked = action == _action, Margin = new Thickness(0, 0, 8, 8), Height = 36,
                Content = $"{action}  {_set.Filters.Count(f => f.Action == action)}",
            };
            tab.Click += (_, _) => Show(action, 0);
            Tabs.Children.Add(tab);
        }
        FilterList.Items.Clear();
        var listed = Listed;
        foreach (var f in listed) FilterList.Items.Add(new ListBoxItem { Content = Card(f) });
        FilterList.SelectedIndex = listed.Count == 0 ? -1 : Math.Clamp(select, 0, listed.Count - 1);
        _loading = false;
        ShowEditor();
        if (FilterList.SelectedItem != null) FilterList.ScrollIntoView(FilterList.SelectedItem);
    }

    private DockPanel Card(Filter f)
    {
        var row = new DockPanel { Opacity = f.Enabled ? 1 : 0.5 };
        var on = new CheckBox { Style = (Style)FindResource("Switch"), Background = Paint(f.Action), IsChecked = f.Enabled, IsEnabled = !_set.BuiltIn, ToolTip = "Turn this filter on or off" };
        on.Click += (_, _) =>
        {
            f.Enabled = on.IsChecked == true;
            row.Opacity = f.Enabled ? 1 : 0.5;
            Edited();
        };
        DockPanel.SetDock(on, Dock.Right);
        row.Children.Add(on);
        row.Children.Add(new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = Paint(f.Action), Margin = new Thickness(0, 1, 11, 1) });
        var text = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        text.Children.Add(Say(f.Name.Length > 0 ? f.Name : "(no name)", weight: FontWeights.SemiBold, trim: true));
        text.Children.Add(Say(Summary(f), soft: true, size: 12, trim: true));
        row.Children.Add(text);
        return row;
    }

    private static string Summary(Filter f)
    {
        var parts = new List<string>();
        if (f.Rarities.Count > 0) parts.Add(string.Join("/", f.Rarities));
        parts.Add(f.Classes.Count switch { 0 when f.Bases.Count > 0 => f.Bases.Count == 1 ? f.Bases[0] : $"{f.Bases.Count} bases", 0 => "any type", 1 => f.Classes[0], _ => $"{f.Classes.Count} types" });
        parts.AddRange(f.StatGroups.Where(g => g.Stats.Count > 0).Select(g => g.Match switch
        {
            StatMatch.AtLeast => $"{g.Count}+ of {g.Stats.Count}",
            StatMatch.None => $"none of {g.Stats.Count}",
            _ => g.Stats.Count == 1 ? g.Stats[0].Stat : $"all {g.Stats.Count}",
        }));
        return string.Join(", ", parts.Where(p => p.Length > 0));
    }

    private void CopyFilter()
    {
        if (Selected is not { } f) return;
        var copy = FilterSet.Copy(f);
        copy.Name += " copy";
        Insert(copy);
    }

    private void Insert(Filter filter)
    {
        _set.Filters.Add(filter);
        ShowFilters(int.MaxValue);
        Edited();
    }

    private void RemoveFilter()
    {
        if (Selected is not { } f || Ask("Delete filter", $"Delete \"{f.Name}\"?", "Delete") == null) return;
        var at = FilterList.SelectedIndex;
        _set.Filters.Remove(f);
        ShowFilters(at);
        Edited();
    }

    // ---- editor

    private void ShowEditor()
    {
        CopyButton.IsEnabled = RemoveButton.IsEnabled = !_set.BuiltIn && Selected != null;
        _rolled.Clear();
        Editor.Children.Clear();
        Editor.Children.Add(Panel(_result));
        if (_set.BuiltIn)
        {
            var copy = Push("Duplicate to edit", "Primary", DuplicateSet);
            copy.Margin = default;
            DockPanel.SetDock(copy, Dock.Right);
            var banner = new DockPanel();
            banner.Children.Add(copy);
            banner.Children.Add(Say("This set is built in. Make your own copy to change it.", soft: true));
            Editor.Children.Add(Panel(banner));
        }
        if (Selected is { } f)
        {
            var fields = new StackPanel { IsEnabled = !_set.BuiltIn };
            Fields(fields, f);
            Editor.Children.Add(fields);
        }
        else Editor.Children.Add(Panel(Say($"No {_action} filters in this set yet.", soft: true)));
        ShowResult();
    }

    private void Fields(StackPanel to, Filter f)
    {
        var basics = new StackPanel();
        to.Children.Add(Panel(basics));
        var name = Box(f.Name, "Filter name", t => { f.Name = t; RefreshCard(f); });
        var action = Choice(FilterEngine.Order.Cast<object>(), f.Action, 150, v =>
        {
            f.Action = _action = (Verdict)v;
            Edited();
            Dispatcher.BeginInvoke(() => ShowFilters(Listed.IndexOf(f))); // rebuilds this very box, so not from inside its event
        });
        action.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(action, Dock.Right);
        var first = new DockPanel();
        first.Children.Add(action);
        first.Children.Add(name);
        basics.Children.Add(Field("Name and label", first));

        var types = new WrapPanel();
        ShowTypes(types, f);
        basics.Children.Add(Field("Item types", types));

        var bases = new TextBox { Text = string.Join(", ", f.Bases), Tag = "Any base, or names like: Sapphire Ring, Solar Amulet", TextWrapping = TextWrapping.Wrap };
        bases.TextChanged += (_, _) =>
        {
            f.Bases = bases.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            RefreshCard(f);
            Edited();
        };
        basics.Children.Add(Field("Base types, with commas between", bases));

        var rarities = new WrapPanel();
        foreach (var (rarity, colour) in FilterEngine.Rarities.Zip(["#D5DCF5", "#8A9BFF", "#FFE066", "#FF9D5C"]))
            rarities.Children.Add(Chip(rarity, f.Rarities, Solid(colour), f));
        basics.Children.Add(Field("Rarity (none picked means any)", rarities));

        var more = new WrapPanel();
        void Add(string label, params UIElement[] controls)
        {
            var row = Line(controls);
            var field = Field(label, row);
            field.Margin = new Thickness(0, 12, 22, 0);
            more.Children.Add(field);
        }
        Add("Item level", NumberBox(f.MinItemLevel, "min", v => f.MinItemLevel = (int?)v), Say("to", soft: true, margin: 8), NumberBox(f.MaxItemLevel, "max", v => f.MaxItemLevel = (int?)v));
        Add("Corrupted", YesNo(f.Corrupted, v => f.Corrupted = v));
        Add("Identified", YesNo(f.Identified, v => f.Identified = v));
        basics.Children.Add(more);

        foreach (var group in f.StatGroups)
        {
            var and = Pill("AND", (Brush)FindResource("Hover"), (Brush)FindResource("Ink"));
            and.HorizontalAlignment = HorizontalAlignment.Center;
            and.Margin = new Thickness(0, -6, 0, 6);
            to.Children.Add(and);
            to.Children.Add(Panel(Group(f, group)));
        }
        to.Children.Add(Push("+ Add a stat group", "Ghost", () =>
        {
            f.StatGroups.Add(new StatGroup { Match = StatMatch.AtLeast, Stats = [new StatFilter()] });
            Rebuild(f);
        }));
        var hint = Say("An item has to pass every group. So for a build: one group for at least 3 general stats, and another for at least 1 of the stats the build needs.", soft: true, size: 12.5);
        hint.TextWrapping = TextWrapping.Wrap;
        to.Children.Add(hint);
    }

    private StackPanel Group(Filter f, StatGroup group)
    {
        var box = new StackPanel();
        var count = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        void Count()
        {
            count.Visibility = group.Match == StatMatch.AtLeast ? Visibility.Visible : Visibility.Collapsed;
            count.Children.Clear();
            void Step(int by)
            {
                group.Count = Math.Clamp(group.Count + by, 1, Math.Max(1, group.Stats.Count));
                Count();
                RefreshCard(f);
                Edited();
            }
            count.Children.Add(Push("−", "Quiet", () => Step(-1)));
            count.Children.Add(Say(group.Count.ToString(CultureInfo.CurrentCulture), weight: FontWeights.Bold, size: 17, margin: 4));
            count.Children.Add(Push("+", "Quiet", () => Step(1)));
            count.Children.Add(Say($"of these {group.Stats.Count}", margin: 4));
        }
        Count();
        var match = Choice(Matches, Matches[(int)group.Match], 145, v =>
        {
            group.Match = (StatMatch)Array.IndexOf(Matches, (string)v);
            Count();
            RefreshCard(f);
            Edited();
        });
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var remove = Push("Remove group", "Quiet", () => { f.StatGroups.Remove(group); Rebuild(f); });
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        head.Children.Add(Line(Say("Must have", weight: FontWeights.SemiBold), new Border { Width = 10 }, match, count));
        box.Children.Add(head);

        foreach (var stat in group.Stats)
        {
            var pick = new ComboBox
            {
                IsEditable = true, StaysOpenOnEdit = true, ItemsSource = ItemStats.Names, Text = stat.Stat,
                ToolTip = "Pick a stat, or type a mod as the item shows it with # for the number, like: #% increased Light Radius",
            };
            NoWheel(pick);
            pick.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
            {
                if (stat.Stat == pick.Text) return;
                stat.Stat = pick.Text;
                RefreshCard(f);
                Edited();
            }));
            var rolled = Say("", size: 12.5);
            rolled.Width = 64;
            rolled.TextAlignment = TextAlignment.Right;
            rolled.ToolTip = "What the last item you read has";
            _rolled.Add((stat, rolled));
            var end = Line(new Border { Width = 8 }, NumberBox(stat.Min, "min", v => stat.Min = v), Say("to", soft: true, margin: 8), NumberBox(stat.Max, "max", v => stat.Max = v),
                rolled, Push("✕", "Quiet", () => { group.Stats.Remove(stat); group.Count = Math.Clamp(group.Count, 1, Math.Max(1, group.Stats.Count)); Rebuild(f); }));
            DockPanel.SetDock(end, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            row.Children.Add(end);
            row.Children.Add(pick);
            box.Children.Add(row);
        }
        var add = Push("+ Add stat", "Quiet", () => { group.Stats.Add(new StatFilter()); Rebuild(f); });
        add.HorizontalAlignment = HorizontalAlignment.Left;
        box.Children.Add(add);
        return box;
    }

    /// <summary>The chosen types as chips, and a button that opens all of them.</summary>
    private void ShowTypes(WrapPanel types, Filter f)
    {
        types.Children.Clear();
        foreach (var c in f.Classes)
        {
            var pill = Pill(c, (Brush)FindResource("Hover"), (Brush)FindResource("Ink"));
            pill.Margin = new Thickness(0, 0, 6, 6);
            types.Children.Add(pill);
        }
        if (f.Classes.Count == 0) types.Children.Add(Say("Any type", soft: true, margin: 4));
        var all = new WrapPanel { Width = 520 };
        foreach (var type in Footprint.Gear.Concat(f.Classes).Distinct(StringComparer.OrdinalIgnoreCase).Order())
            all.Children.Add(Chip(type, f.Classes, (Brush)FindResource("Accent"), f));
        var change = Push("Change", "Quiet", () => { });
        var popup = new Popup
        {
            PlacementTarget = change, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 6,
            Child = new Border
            {
                Background = Solid("#1A2140"), BorderBrush = Solid("#3A4880"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 14, 8, 8), Child = all,
            },
        };
        popup.Closed += (_, _) => ShowTypes(types, f);
        change.Click += (_, _) => popup.IsOpen = true;
        types.Children.Add(change);
        types.Children.Add(popup);
    }

    /// <summary>A toggle that puts its text in or out of the list.</summary>
    private ToggleButton Chip(string text, List<string> list, Brush colour, Filter f)
    {
        var chip = new ToggleButton { Style = (Style)FindResource("Chip"), Content = text, Background = colour, IsChecked = list.Contains(text, StringComparer.OrdinalIgnoreCase) };
        chip.Click += (_, _) =>
        {
            list.RemoveAll(x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (chip.IsChecked == true) list.Add(text);
            RefreshCard(f);
            Edited();
        };
        return chip;
    }

    // ---- saving and the last item

    private void RefreshCard(Filter f)
    {
        var at = Listed.IndexOf(f);
        if (at >= 0 && at < FilterList.Items.Count) ((ListBoxItem)FilterList.Items[at]).Content = Card(f);
    }

    private void Rebuild(Filter f)
    {
        RefreshCard(f);
        Edited();
        Dispatcher.BeginInvoke(ShowEditor);
    }

    private void Edited()
    {
        if (_loading) return;
        _unsaved = _set;
        _save.Stop();
        _save.Start();
        ShowResult();
    }

    private void Flush()
    {
        _save.Stop();
        if (_unsaved is not { } set) return;
        _unsaved = null;
        Try(() => _store.Save(set));
        _changed();
    }

    private void ShowResult()
    {
        _result.Children.Clear();
        if (_lastItem() is not { } item)
        {
            var hint = Say("Side-click an item in the game and it shows here, with the filter that catches it.", soft: true);
            hint.TextWrapping = TextWrapping.Wrap;
            _result.Children.Add(hint);
            foreach (var (_, shown) in _rolled) shown.Text = "";
            return;
        }
        var stats = new ItemStats(item);
        var decision = FilterEngine.Evaluate(item, _set);
        var row = new DockPanel();
        var pill = decision == null ? Pill("No label", (Brush)FindResource("Hover"), (Brush)FindResource("Ink")) : Pill(decision.Verdict.ToString(), Paint(decision.Verdict));
        DockPanel.SetDock(pill, Dock.Right);
        row.Children.Add(pill);
        var text = new StackPanel();
        text.Children.Add(Say($"{item.Name}, {item.Base}", weight: FontWeights.SemiBold, trim: true));
        var matches = Selected is { } f && FilterEngine.Matches(f, item, stats);
        text.Children.Add(Say("Your last item. " + (decision == null ? "Never labelled." : $"Caught by: {decision.Reason}.")
                              + (Selected == null ? "" : matches ? Selected!.Action == Verdict.Craft && !FilterEngine.ForCrafting(item, _set.CraftUpTo) ? " It matches the filter below, but is too rare for Craft on." : " It matches the filter below." : " It doesn't match the filter below."), soft: true, size: 12.5, trim: true));
        row.Children.Add(text);
        _result.Children.Add(row);
        foreach (var (stat, shown) in _rolled)
        {
            var value = stat.Stat.Trim().Length == 0 ? null : stats.Value(stat.Stat);
            var good = value != null && !(value < stat.Min) && !(value > stat.Max);
            shown.Text = value == null ? "–" : (good ? "✓ " : "") + value.Value.ToString("0.#", CultureInfo.CurrentCulture);
            shown.Foreground = good ? Paint(Verdict.Market) : value == null ? (Brush)FindResource("Soft") : (Brush)FindResource("Hot");
        }
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
        {
            Ask("That didn't work", e.Message, "OK", cancel: false);
        }
    }

    /// <summary>A question, with a text box if there is a value to change. Null when cancelled.</summary>
    private string? Ask(string title, string? message, string yes, string? value = null, bool cancel = true)
    {
        var body = new StackPanel { Width = 360 };
        var window = new Window
        {
            Title = title, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Topmost = Topmost, FontFamily = FontFamily, FontSize = FontSize, Resources = Resources,
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Content = new Border { Background = (Brush)FindResource("Back"), BorderBrush = Solid("#3A4880"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(22), Child = body },
        };
        if (IsVisible) window.Owner = this;
        var heading = Say(title, weight: FontWeights.Bold, size: 17);
        heading.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(heading);
        if (message != null)
        {
            var text = Say(message, soft: true);
            text.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(text);
        }
        var box = new TextBox { Text = value ?? "", MaxLength = 80 };
        if (value != null) body.Children.Add(box);
        var ok = Push(yes, "Primary", () => window.DialogResult = true);
        ok.IsDefault = true;
        var buttons = Line(ok);
        buttons.Margin = new Thickness(0, 18, 0, -8);
        if (cancel)
        {
            var no = Push("Cancel", "Ghost", () => window.DialogResult = false);
            no.IsCancel = true;
            buttons.Children.Add(no);
        }
        body.Children.Add(buttons);
        window.Loaded += (_, _) => { if (value != null) { box.Focus(); box.SelectAll(); } };
        return window.ShowDialog() == true && (value == null || box.Text.Trim().Length > 0) ? box.Text : null;
    }

    private TextBox Box(string text, string hint, Action<string> changed)
    {
        var box = new TextBox { Text = text, Tag = hint, MaxLength = 80 };
        box.TextChanged += (_, _) => { changed(box.Text); Edited(); };
        return box;
    }

    private TextBox NumberBox(double? value, string hint, Action<double?> changed) => Number(value, hint, v => { changed(v); Edited(); });

    private ComboBox YesNo(bool? value, Action<bool?> changed) =>
        Choice(["Any", "Yes", "No"], value switch { null => "Any", true => "Yes", _ => "No" }, 84, v =>
        {
            changed((string)v switch { "Any" => null, "Yes" => true, _ => false });
            Edited();
        });
}
