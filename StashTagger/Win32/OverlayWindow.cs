using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using StashTagger.Core;

namespace StashTagger.Win32;

/// <summary>Click-through, never-focused window over the game, drawn with per-pixel alpha.</summary>
internal sealed class OverlayWindow : Form, IOverlayView
{
    private readonly GameWindow _game;
    private Scene? _scene;
    private Rectangle _shownAt;

    public OverlayWindow(GameWindow game)
    {
        _game = game;
        // Set before the handle exists: changing these later would recreate the window.
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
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

    public void Remove()
    {
        _scene = null;
        if (!Visible) return; // nothing to wait for
        HideNow();
        // Two composition passes, so the next capture can't still contain the overlay.
        Native.DwmFlush();
        Native.DwmFlush();
    }

    public void Show(Scene? scene)
    {
        _scene = scene;
        _shownAt = Rectangle.Empty;
        Sync();
    }

    /// <summary>Follows the game: hidden whenever it isn't in front.</summary>
    public void Sync()
    {
        if (_scene == null || !_game.Active || _game.Client.Size != _scene.Size)
        {
            HideNow();
            return;
        }
        if (Visible && _shownAt == _game.Client) return;
        _shownAt = _game.Client;
        Bounds = _shownAt;
        using var bitmap = OverlayRenderer.Render(_scene);
        Push(Handle, bitmap, _shownAt.Location); // before showing, or the previous picture would flash up first
        if (!Visible) base.Show();
    }

    private void HideNow()
    {
        if (Visible) Hide();
    }

    /// <summary>Puts a picture on a layered window and moves it there.</summary>
    internal static void Push(IntPtr window, Bitmap bitmap, Point position)
    {
        var screen = Native.GetDC(IntPtr.Zero);
        var memory = Native.CreateCompatibleDC(screen);
        var handle = bitmap.GetHbitmap(Color.FromArgb(0)); // keeps the premultiplied alpha
        var previous = Native.SelectObject(memory, handle);
        try
        {
            var size = bitmap.Size;
            var source = Point.Empty;
            var blend = new Native.Blend { SourceAlpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
            Native.UpdateLayeredWindow(window, screen, ref position, ref size, memory, ref source, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally
        {
            Native.SelectObject(memory, previous);
            Native.DeleteObject(handle);
            Native.DeleteDC(memory);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
