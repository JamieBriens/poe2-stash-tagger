using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;

namespace StashTagger.UI;

/// <summary>A small card over the game or the desktop. It never takes the focus, and without buttons clicks go through it.</summary>
public sealed class Toast : ThemedWindow
{
    private readonly TextBlock _text;
    private readonly StackPanel _buttons;

    public Toast(string title, string text, string? small = null, params (string Label, string Style, Action Click)[] buttons)
    {
        Dress("StashTagger", 430);
        (Topmost, ShowActivated, ShowInTaskbar, WindowStartupLocation) = (true, false, false, WindowStartupLocation.Manual);
        (Left, Top) = (-9000, -9000); // moved into place once its size is known
        var body = new StackPanel();
        body.Children.Add(Header(title, buttons.Length > 0 ? Close : null));
        _text = Say(text);
        (_text.TextWrapping, _text.LineHeight) = (TextWrapping.Wrap, 21);
        body.Children.Add(_text);
        _buttons = Line([.. buttons.Select(b => (UIElement)Push(b.Label, b.Style, b.Click))]);
        _buttons.Margin = new Thickness(0, 12, 0, -8);
        if (buttons.Length > 0) body.Children.Add(_buttons);
        if (small != null)
        {
            var note = Say(small, soft: true, size: 11.5);
            (note.TextWrapping, note.Margin) = (TextWrapping.Wrap, new Thickness(0, 10, 0, 0));
            body.Children.Add(note);
        }
        Content = Framed(body);
        SourceInitialized += (_, _) => Win32.Native.Float(new WindowInteropHelper(this).Handle, clickThrough: buttons.Length == 0);
    }

    /// <summary>Shows other text, with the buttons gone while something is happening.</summary>
    public void Say(string text, bool buttons)
    {
        _text.Text = text;
        _buttons.Visibility = buttons ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="area">Screen pixels: the game, or a monitor's working area.</param>
    /// <param name="corner">Bottom right, instead of the top middle.</param>
    /// <param name="stay">Zero stays until it is closed.</param>
    public void Show(Rectangle area, bool corner, TimeSpan stay)
    {
        Show();
        UpdateLayout();
        var window = new WindowInteropHelper(this).Handle;
        // Twice: moving to a monitor with another scale changes its size.
        for (var i = 0; i < 2; i++)
        {
            Win32.Native.GetWindowRect(window, out var at);
            var (w, h) = (at.Right - at.Left, at.Bottom - at.Top);
            var (x, y) = corner ? (area.Right - w - 16, area.Bottom - h - 16) : (area.Left + (area.Width - w) / 2, area.Top + area.Height / 14);
            Win32.Native.SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010 /* same size, order and focus */);
        }
        if (stay == TimeSpan.Zero) return;
        var timer = new DispatcherTimer { Interval = stay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        };
        timer.Start();
    }
}
