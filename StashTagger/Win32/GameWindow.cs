using System.Diagnostics;

namespace StashTagger.Win32;

/// <summary>Which window is in front and where its client area is. Not screen reading.</summary>
internal sealed class GameWindow
{
    private volatile IntPtr _handle;

    public Rectangle Client { get; private set; }
    public IntPtr Handle => _handle;
    /// <summary>The game's own log file, if it is where it should be.</summary>
    public string? Log { get; private set; }
    private IntPtr _logOf;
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
        if (_logOf == window) return;
        _logOf = window;
        Log = Native.ProgramOf(window) is { } program && Path.Combine(Path.GetDirectoryName(program)!, "logs", "Client.txt") is var log && File.Exists(log) ? log : null;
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
