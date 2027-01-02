using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StashTagger.Core;
using StashTagger.Setup;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace StashTagger.UI;

/// <summary>What the General tab shows and changes.</summary>
public sealed class GeneralSettings
{
    public required AppOptions Options { get; init; }
    public required Settings Settings { get; init; }
    /// <summary>Keeps one value of settings.json and puts it to use. Throws if the file can't be written.</summary>
    public required Action<string, object> Change { get; init; }
    public required Action Save { get; init; }
    public required string Version { get; init; }
    public required Action<bool> ChooseTests { get; init; }
    public required Action Check { get; init; }
    public required Action OpenFile { get; init; }
}

public sealed partial class FilterWindow
{
    private GeneralSettings? _general;
    private Button? _asking; // the button that waits for a key
    private Action<int>? _answer;

    public void Use(GeneralSettings general)
    {
        _general = general;
        Pages.Visibility = Visibility.Visible;
        FiltersTab.Click += (_, _) => Turn(false);
        GeneralTab.Click += (_, _) => Turn(true);
        PreviewKeyDown += (_, e) =>
        {
            if (_asking == null) return;
            e.Handled = true;
            var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
            if (key == Key.Escape) StopAsking();
            else if (key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)) Pressed(KeyInterop.VirtualKeyFromKey(key));
        };
        PreviewMouseDown += (_, e) =>
        {
            if (_asking == null) return;
            e.Handled = true;
            if (e.ChangedButton is MouseButton.Left or MouseButton.Right) StopAsking();
            else Pressed((int)(e.ChangedButton switch { MouseButton.Middle => Keys.MButton, MouseButton.XButton1 => Keys.XButton1, _ => Keys.XButton2 }));
        };
        Deactivated += (_, _) => StopAsking();
        Turn(false);
    }

    /// <summary>To one of the two tabs.</summary>
    public void Turn(bool general)
    {
        if (_general == null) return;
        StopAsking();
        (FiltersTab.IsChecked, GeneralTab.IsChecked) = (!general, general);
        FiltersPage.Visibility = general ? Visibility.Collapsed : Visibility.Visible;
        GeneralPage.Visibility = general ? Visibility.Visible : Visibility.Collapsed;
        if (general) ShowGeneral();
    }

    /// <summary>As if this key or button was pressed while choosing one.</summary>
    public void Pressed(int code)
    {
        var answer = _answer;
        StopAsking();
        answer?.Invoke(code);
    }

    /// <summary>Waits for the new key, as a click on its button does.</summary>
    public void AskKey(string what) => GeneralLeft.Children.OfType<Border>().SelectMany(b => ((System.Windows.Controls.Panel)b.Child).Children.OfType<DockPanel>())
        .SelectMany(d => d.Children.OfType<Button>()).First(b => what.Equals(b.Tag)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private void StopAsking()
    {
        if (_asking == null) return;
        (_asking, _answer) = (null, null);
        ShowGeneral();
    }

    private void ShowGeneral()
    {
        var (o, s) = (_general!.Options, _general.Settings);
        GeneralLeft.Children.Clear();
        GeneralRight.Children.Clear();

        GeneralLeft.Children.Add(Group("Keys", "Click a key, then press the new one. It works straight away.",
            KeyRow("Label an item", "With Alt: and its price. With Ctrl: market search. With Shift: this window.", KeyChoice.Tag, s.TagKey),
            KeyRow("Clear the labels", null, KeyChoice.Clear, s.ClearKey),
            KeyRow("Grid type", "Automatic, normal or quad, if it guessed wrong.", KeyChoice.Quad, s.ToggleQuadKey),
            KeyRow("Inventory", "The game's own key, which still opens it. Currency in it gets labelled.", KeyChoice.Inventory, s.InventoryKey)));
        GeneralLeft.Children.Add(Group("Reading", null,
            SwitchRow("Label with the first press", "Each press then takes a picture and copies the item. Grinding Gear Games' rules don't clearly allow both. Off: the first press on a tab only looks at its layout.",
                s.ScanWithFirstItem, on => Try(() => _general.Change("scanWithFirstItem", on)))));

        GeneralRight.Children.Add(Group("On screen", null,
            SwitchRow("Currency exchange values", "For gems, runes and other currency, expedition rewards, and the currency tab. From poe.ninja.", o.RewardValues, on => o.RewardValues = on),
            SwitchRow("Keys beside the mouse", null, o.KeyHints, on => o.KeyHints = on)));

        var kinds = new WrapPanel { Margin = new Thickness(0, 10, 0, -6) };
        foreach (var kind in StashTabs.Kinds)
        {
            var chip = new ToggleButton { Content = kind, Style = (Style)FindResource("Chip"), IsChecked = o.NoTabFor?.Contains(kind) != true };
            chip.Click += (_, _) =>
            {
                o.NoTabFor = [.. (o.NoTabFor ?? []).Where(k => k != kind), .. chip.IsChecked == true ? Array.Empty<string>() : [kind]];
                _general.Save();
            };
            kinds.Children.Add(chip);
        }
        GeneralRight.Children.Add(Group("Currency in the inventory", null,
            SwitchRow("Label what goes in a stash tab", null, o.StashLabels, on => o.StashLabels = on),
            SwitchRow("Also when a click opens the stash", "In towns and hideouts.", o.StashLabelsOnClick, on => o.StashLabelsOnClick = on),
            Spaced(Say("I have a tab for:", soft: true)), kinds));

        var versions = Choice(["Release versions", "Test versions"], o.WantsTests(Updates.Current) ? "Test versions" : "Release versions", 170, v => _general.ChooseTests((string)v == "Test versions"));
        versions.ToolTip = "Test versions come out sooner and may have faults. Choosing release versions offers the way back.";
        var get = Push("Check now", "Ghost", _general.Check);
        get.Margin = new Thickness(8, 0, 0, 0);
        GeneralRight.Children.Add(Group("Updates", $"You have {_general.Version}.",
            SwitchRow("Check when starting", null, o.CheckForUpdates, on => o.CheckForUpdates = on),
            Spaced(Line(versions, get))));

        var file = Push("Open settings.json", "Quiet", _general.OpenFile);
        file.HorizontalAlignment = HorizontalAlignment.Left;
        file.ToolTip = "For the rest: nudging the grids, the keys that close the stash, how long messages stay. Restart StashTagger after editing it.";
        GeneralLeft.Children.Add(file);
    }

    private static FrameworkElement Spaced(FrameworkElement element)
    {
        element.Margin = new Thickness(0, 12, 0, 0);
        return element;
    }

    private Border Group(string title, string? note, params UIElement[] rows)
    {
        var body = new StackPanel();
        body.Children.Add(Say(title, weight: FontWeights.Bold, size: 15.5));
        if (note != null) body.Children.Add(Note(note));
        foreach (var row in rows) body.Children.Add(row);
        return Panel(body);
    }

    private TextBlock Note(string text)
    {
        var note = Say(text, soft: true, size: 12.5);
        (note.TextWrapping, note.Margin) = (TextWrapping.Wrap, new Thickness(0, 2, 0, 0));
        return note;
    }

    private DockPanel Row(string name, string? note, FrameworkElement control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        control.Margin = new Thickness(16, 0, 0, 0);
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Say(name));
        if (note != null) text.Children.Add(Note(note));
        row.Children.Add(text);
        return row;
    }

    private DockPanel SwitchRow(string name, string? note, bool on, Action<bool> changed)
    {
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, Background = (Brush)FindResource("Hot") };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        box.Click += (_, _) => { changed(box.IsChecked == true); _general!.Save(); ShowGeneral(); };
        return Row(name, note, box);
    }

    private DockPanel KeyRow(string name, string? note, string what, string word)
    {
        Button button = null!;
        button = Push(KeyChoice.Name(word), "Ghost", () =>
        {
            (_asking, _answer) = (button, code => Choose(what, code));
            button.Content = "Press a key...";
            button.BorderBrush = (Brush)FindResource("Hot");
        });
        (button.Tag, button.MinWidth, button.VerticalAlignment, button.ToolTip) = (what, 150, VerticalAlignment.Center, "Click, then press a key or a mouse button. Esc keeps the old one.");
        var row = Row(name, note, button);
        if (what != KeyChoice.Inventory || word.Trim().Length == 0) return row;
        var off = Push("Off", "Quiet", () => { Try(() => _general!.Change(what, "")); ShowGeneral(); });
        (off.Margin, off.VerticalAlignment, off.ToolTip) = (new Thickness(8, 0, 0, 0), VerticalAlignment.Center, "The inventory key then does nothing extra.");
        DockPanel.SetDock(off, Dock.Right);
        row.Children.Insert(0, off);
        return row;
    }

    private void Choose(string what, int code)
    {
        if (KeyChoice.Problem(_general!.Settings, what, code) is { } problem)
        {
            Ask("Choose another key", problem, "OK", cancel: false);
            return;
        }
        // Ours never reach the game, and that goes for its chat too.
        if (what != KeyChoice.Inventory && (Keys)code is (>= Keys.A and <= Keys.Z) or (>= Keys.D0 and <= Keys.D9)
            && Ask("Use a letter or number?", $"The game won't get {KeyChoice.Name(KeyChoice.Word(code))} any more while StashTagger runs, also when you type in the chat.", "Use it", cancel: true) == null) return;
        Try(() => _general.Change(what, KeyChoice.Word(code)));
        ShowGeneral();
    }
}
