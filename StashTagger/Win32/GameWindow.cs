using System.Diagnostics;

namespace StashTagger.Win32;

/// <summary>Which window is in front and where its client area is. Not screen reading.</summary>
internal sealed class GameWindow
{
    private volatile IntPtr _handle;

    public Rectangle Client { get; private set; }
    public IntPtr Handle => _handle;
    public bool Active => _handle != IntPtr.Zero;

    /// <summary>Cheap enough for the hook callback.</summary>
    public bool IsForeground() => _handle != IntPtr.Zero && Native.GetForegroundWindow() == _handle;

    public void Refresh()
    {
        var window = Native.GetForegroundWindow();
        if (window == IntPtr.Zero || !IsGame(window) || !Native.GetClientRect(window, out var r) || r.Right <= 0 || r.Bottom <= 0)
        {
            _handle = IntPtr.Zero;
            return;
        }
        var origin = Point.Empty;
        Native.ClientToScreen(window, ref origin);
        Client = new Rectangle(origin, new Size(r.Right, r.Bottom));
        _handle = window;
    }

    private static bool IsGame(IntPtr window)
    {
        Native.GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
