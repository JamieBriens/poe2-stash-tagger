using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>The key hints beside the mouse. Click-through and never focused; uses the mouse's position and nothing else.</summary>
internal sealed class HintWindow : Form
{
    private readonly GameWindow _game;
    private readonly Func<Point, HintKind?> _under;
    private string _tagKey, _clearKey;
    private readonly System.Windows.Forms.Timer _move = new() { Interval = 15 };
    private Bitmap? _picture;
    private (HintKind Kind, float Scale)? _drawn;
    private Point _at;

    /// <param name="under">What is known to be at a point in the game's window, or null for no hints.</param>
    public HintWindow(GameWindow game, Func<Point, HintKind?> under, string tagKey, string clearKey)
    {
        (_game, _under, _tagKey, _clearKey) = (game, under, tagKey, clearKey);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        _move.Tick += (_, _) => Follow();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE
                         | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return p;
        }
    }

    protected override bool ShowWithoutActivation => true;

    public void UseKeys(string tagKey, string clearKey) => (_tagKey, _clearKey, _drawn) = (tagKey, clearKey, null);

    /// <summary>Only runs while it could have something to show.</summary>
    public void Run(bool on)
    {
        if (_move.Enabled == on) return;
        _move.Enabled = on;
        if (!on) Hide();
    }

    /// <summary>Off the screen before a picture is taken, and surely gone when this returns.</summary>
    public void OutOfThePicture()
    {
        if (!Visible) return;
        Hide();
        Native.DwmFlush();
        Native.DwmFlush();
    }

    private void Follow()
    {
        var client = _game.Client;
        if (!_game.IsForeground() || !Native.GetCursorPos(out var mouse) || !client.Contains(mouse)
            || _under(new Point(mouse.X - client.X, mouse.Y - client.Y)) is not { } kind)
        {
            if (Visible) Hide();
            return;
        }
        var scale = client.Height / (float)Geometry.ReferenceHeight;
        var fresh = _picture == null || _drawn != (kind, scale);
        if (fresh)
        {
            _picture?.Dispose();
            _picture = KeyHints.Render(KeyHints.For(kind, _tagKey, _clearKey), scale);
            _drawn = (kind, scale);
        }
        var place = KeyHints.Place(_picture!.Size, new Point(mouse.X - client.X, mouse.Y - client.Y), client.Size, scale);
        place.Offset(client.Location);
        if (Visible && !fresh && place == _at) return;
        _at = place;
        if (fresh || !Visible) OverlayWindow.Push(Handle, _picture, place);
        else Native.SetWindowPos(Handle, IntPtr.Zero, place.X, place.Y, 0, 0, 0x0001 | 0x0004 | 0x0010 /* same size, order and focus */);
        if (Visible) return;
        Bounds = new Rectangle(place, _picture.Size);
        Show();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _move.Dispose();
            _picture?.Dispose();
        }
        base.Dispose(disposing);
    }
}
