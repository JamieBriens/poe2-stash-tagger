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

/// <summary>The look and the small controls our windows share.</summary>
public abstract class ThemedWindow : Window
{
    public void SavePicture(string file)
    {
        Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // let it finish drawing
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)Content);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var output = File.Create(file);
        png.Save(output);
    }


    /// <summary>The look every window of ours has: dark, rounded, no Windows frame.</summary>
    protected void Dress(string title, double width)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/StashTagger;component/ui/theme.xaml", UriKind.Relative) });
        (Title, Width, SizeToContent) = (title, width, SizeToContent.Height);
        (WindowStyle, AllowsTransparency, Background, ResizeMode) = (WindowStyle.None, true, Brushes.Transparent, ResizeMode.NoResize);
        (FontFamily, FontSize, UseLayoutRounding) = (new System.Windows.Media.FontFamily("Segoe UI"), 13.5, true);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }

    protected DockPanel Header(string title, Action? close)
    {
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
        if (close != null)
        {
            var button = Push("\u2715", "Quiet", close);
            DockPanel.SetDock(button, Dock.Right);
            top.Children.Add(button);
        }
        top.Children.Add(Line(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Background = (Brush)FindResource("Accent") },
            new Border { Width = 11 }, Say(title, weight: FontWeights.Bold, size: 17)));
        top.MouseLeftButtonDown += (_, _) => DragMove();
        return top;
    }

    protected Border Framed(UIElement body) => new()
    {
        Background = (Brush)FindResource("Back"), BorderBrush = Solid("#33407A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
        Padding = new Thickness(20, 16, 20, 18), Child = body,
    };

    protected static SolidColorBrush Solid(string colour) => new((Color)System.Windows.Media.ColorConverter.ConvertFromString(colour));

    /// <summary>The overlay's colours, a little brighter for a dark window.</summary>
    protected static SolidColorBrush Paint(Verdict v) => Solid(v switch
    {
        Verdict.Market => "#4FE08A", Verdict.Check => "#FFD166", Verdict.Craft => "#FF9A57", Verdict.Disenchant => "#C77DFF", _ => "#BFD0F2",
    });

    protected TextBlock Say(string text, bool soft = false, double size = 0, FontWeight? weight = null, bool trim = false, double margin = 0)
    {
        var block = new TextBlock { Text = text, FontWeight = weight ?? FontWeights.Normal, Margin = new Thickness(margin, 0, margin, 0) };
        if (size > 0) block.FontSize = size;
        if (soft) block.Foreground = (Brush)FindResource("Soft");
        if (trim) { block.TextTrimming = TextTrimming.CharacterEllipsis; block.ToolTip = text; }
        return block;
    }

    protected static Border Pill(string text, Brush back, Brush? ink = null) => new()
    {
        Background = back, CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 3, 11, 4), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = ink ?? Solid("#14122A") },
    };

    protected Border Panel(UIElement child)
    {
        if (child is FrameworkElement { Parent: Border old }) old.Child = null; // the result card is reused
        return new Border
        {
            Background = (Brush)FindResource("Card"), BorderBrush = (Brush)FindResource("CardLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12), Child = child,
        };
    }

    protected StackPanel Field(string label, UIElement control)
    {
        var field = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var text = Say(label, soft: true, size: 12);
        text.Margin = new Thickness(1, 0, 0, 5);
        field.Children.Add(text);
        field.Children.Add(control);
        return field;
    }

    protected static StackPanel Line(params UIElement[] controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in controls) line.Children.Add(c);
        return line;
    }

    protected Button Push(string text, string style, Action click)
    {
        var button = new Button { Content = text, Style = (Style)FindResource(style) };
        button.Click += (_, _) => click();
        return button;
    }

    protected static ComboBox Choice(IEnumerable<object> options, object selected, double width, Action<object> changed)
    {
        var box = new ComboBox { ItemsSource = options.ToList(), SelectedItem = selected, Width = width };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem != null) changed(box.SelectedItem); };
        NoWheel(box);
        return box;
    }

    /// <summary>Scrolling the editor must scroll it, not change the box that happens to be under the mouse.</summary>
    protected static void NoWheel(ComboBox box) => box.PreviewMouseWheel += (_, e) =>
    {
        if (box.IsDropDownOpen) return;
        e.Handled = true;
        (box.Parent as UIElement)?.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    };


    protected TextBox Number(double? value, string hint, Action<double?> changed)
    {
        var box = new TextBox { Text = value?.ToString(CultureInfo.CurrentCulture) ?? "", Width = 66, Tag = hint, MaxLength = 8 };
        box.TextChanged += (_, _) =>
        {
            var empty = box.Text.Trim().Length == 0;
            var ok = double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) && Math.Abs(v) < 1e7;
            box.Foreground = ok || empty ? (Brush)FindResource("Ink") : Brushes.Red; // not a number: the old value stays
            if (!ok && !empty) return;
            changed(empty ? null : v);
        };
        return box;
    }

}
