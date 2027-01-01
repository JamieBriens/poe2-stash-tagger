using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StashTagger.Setup;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Key = System.Windows.Input.Key;

namespace StashTagger.UI;

/// <summary>Installs StashTagger, or removes it.</summary>
public sealed class SetupWindow : ThemedWindow
{
    private readonly TextBlock _problem;
    private readonly Button _go;

    /// <param name="act">Does it, given the two switches. Returns what went wrong, or null when done.</param>
    private SetupWindow(string title, string text, string first, bool firstOn, string? second, bool secondOn, string button, Func<bool, bool, string?> act)
    {
        Dress("StashTagger setup", 470);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var body = new StackPanel();
        body.Children.Add(Header(title, Close));
        var intro = Say(text, soft: true);
        intro.TextWrapping = TextWrapping.Wrap;
        intro.Margin = new Thickness(0, 4, 0, 14);
        body.Children.Add(intro);
        CheckBox Switch(string label, bool on)
        {
            var box = new CheckBox { IsChecked = on, Style = (Style)FindResource("Switch"), Background = (Brush)FindResource("Hot") };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            var words = Say(label, margin: 10);
            words.MouseLeftButtonUp += (_, _) => box.IsChecked = box.IsChecked != true;
            var line = Line(box, words);
            line.Margin = new Thickness(0, 0, 0, 10);
            body.Children.Add(line);
            return box;
        }
        var a = Switch(first, firstOn);
        var b = second == null ? null : Switch(second, secondOn);
        _problem = Say("", size: 12.5);
        (_problem.TextWrapping, _problem.Foreground, _problem.Visibility) = (TextWrapping.Wrap, (Brush)FindResource("Hot"), Visibility.Collapsed);
        body.Children.Add(_problem);
        _go = Push(button, "Primary", () =>
        {
            _go!.IsEnabled = false;
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            if (act(a.IsChecked == true, b?.IsChecked == true) is { } problem)
            {
                (_problem.Text, _problem.Visibility, _go.IsEnabled) = (problem, Visibility.Visible, true);
                return;
            }
            Close();
        });
        _go.Margin = new Thickness(0, 10, 0, 0);
        _go.IsDefault = true;
        body.Children.Add(_go);
        var note = Say("This product isn't affiliated with or endorsed by Grinding Gear Games in any way.", soft: true, size: 11.5);
        note.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(note);
        Content = Framed(body);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public static SetupWindow ToInstall(string version, InstallPlaces places, Func<bool, bool, string?> install)
    {
        var again = File.Exists(places.Exe);
        return new SetupWindow(again ? $"Update to StashTagger {version}" : $"Install StashTagger {version}",
            $"It goes in {places.Folder}, for your Windows account only, so you can delete this setup file afterwards. "
            + "Your filters and settings are kept. Play in windowed or windowed fullscreen.",
            "Put a shortcut on the desktop", !again || File.Exists(places.DesktopLink),
            "Start with Windows", again && Install.StartsWithWindows(places), again ? "Update and start" : "Install and start", install);
    }

    public static SetupWindow ToRemove(Func<bool, bool, string?> remove) =>
        new("Remove StashTagger", "This removes the program and its shortcuts.",
            "Also put my filters and settings in the Recycle Bin", false, null, false, "Remove", remove);
}
