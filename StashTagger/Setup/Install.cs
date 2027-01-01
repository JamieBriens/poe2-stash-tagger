using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;

namespace StashTagger.Setup;

/// <summary>Where an installation puts things. All of it belongs to the user, so no administrator rights are needed.</summary>
/// <param name="RunKey">Under HKEY_CURRENT_USER: what starts with Windows.</param>
/// <param name="UninstallKey">Under HKEY_CURRENT_USER: the entry in Windows' list of apps.</param>
public sealed record InstallPlaces(string Folder, string StartMenu, string Desktop, string RunKey, string UninstallKey)
{
    public static InstallPlaces Real => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "StashTagger"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        @"Software\Microsoft\Windows\CurrentVersion\Run",
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\StashTagger");

    public string Exe => Path.Combine(Folder, "StashTagger.exe");
    public string Notices => Path.Combine(Folder, "THIRD-PARTY-NOTICES.txt");
    public string StartMenuLink => Path.Combine(StartMenu, "StashTagger.lnk");
    public string DesktopLink => Path.Combine(Desktop, "StashTagger.lnk");
}

/// <summary>The setup file is StashTagger itself: installing copies it to its own folder and tells Windows about it.</summary>
public static class Install
{
    public const string Publisher = "JamieBriens";

    /// <param name="desktop">A desktop shortcut: yes, no, or null to leave it as it is.</param>
    /// <param name="startup">Starting with Windows: yes, no, or null to leave it as it is.</param>
    public static void Put(string source, string version, InstallPlaces places, bool? desktop, bool? startup)
    {
        Directory.CreateDirectory(places.Folder);
        // Copied whole first and then swapped in, so a full disk or a power cut never leaves half a program.
        var fresh = places.Exe + ".new";
        File.Copy(source, fresh, true);
        Replace(fresh, places.Exe);
        using (var notices = typeof(Install).Assembly.GetManifestResourceStream("THIRD-PARTY-NOTICES.txt")!)
        using (var file = File.Create(places.Notices)) notices.CopyTo(file);

        Directory.CreateDirectory(places.StartMenu);
        Link(places.StartMenuLink, places.Exe);
        if (desktop == true) Link(places.DesktopLink, places.Exe);
        if (desktop == false) File.Delete(places.DesktopLink);

        if (startup is { } wanted)
            using (var run = Registry.CurrentUser.CreateSubKey(places.RunKey))
                if (wanted) run.SetValue("StashTagger", $"\"{places.Exe}\"");
                else run.DeleteValue("StashTagger", false);

        using var entry = Registry.CurrentUser.CreateSubKey(places.UninstallKey);
        entry.SetValue("DisplayName", "StashTagger");
        entry.SetValue("DisplayVersion", version);
        entry.SetValue("Publisher", Publisher);
        entry.SetValue("DisplayIcon", places.Exe);
        entry.SetValue("InstallLocation", places.Folder);
        entry.SetValue("UninstallString", $"\"{places.Exe}\" --uninstall");
        entry.SetValue("EstimatedSize", (int)(new FileInfo(places.Exe).Length / 1024), RegistryValueKind.DWord);
        entry.SetValue("NoModify", 1, RegistryValueKind.DWord);
        entry.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>A program that has just closed can stay locked for a moment.</summary>
    private static void Replace(string fresh, string old)
    {
        for (var tries = 0; ; tries++)
        {
            try { File.Move(fresh, old, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20) { Thread.Sleep(250); }
            catch { File.Delete(fresh); throw; }
        }
    }

    public static bool StartsWithWindows(InstallPlaces places)
    {
        using var run = Registry.CurrentUser.OpenSubKey(places.RunKey);
        return run?.GetValue("StashTagger") != null;
    }

    /// <summary>Takes away only what Put made. Anything else found in the folder stays, and so does the folder then.</summary>
    /// <returns>The clean-up still running: a program can't delete its own file, so that happens just after it closes.</returns>
    public static Process? Remove(InstallPlaces places)
    {
        File.Delete(places.StartMenuLink);
        File.Delete(places.DesktopLink);
        using (var run = Registry.CurrentUser.OpenSubKey(places.RunKey, true)) run?.DeleteValue("StashTagger", false);
        Registry.CurrentUser.DeleteSubKeyTree(places.UninstallKey, false);
        File.Delete(places.Notices);

        Environment.CurrentDirectory = Path.GetTempPath(); // a folder in use can't be removed
        // The paths go in as variables, so nothing in them is ever read as a command. rmdir only takes an empty folder.
        var clean = new ProcessStartInfo("cmd.exe")
        {
            Arguments = "/d /v:off /s /c \"for /l %i in (1,1,30) do @if exist \"%ST_FILE%\" (del /q \"%ST_FILE%\" 2>nul & if exist \"%ST_FILE%\" ping -n 2 127.0.0.1 >nul) & rmdir \"%ST_FOLDER%\"\"",
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
        };
        clean.Environment["ST_FILE"] = places.Exe;
        clean.Environment["ST_FOLDER"] = places.Folder;
        return Process.Start(clean);
    }

    private static void Link(string file, string target)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
        link.SetDescription("Labels Path of Exile 2 items");
        ((IPersistFile)link).Save(file, true);
        Marshal.FinalReleaseComObject(link);
    }

    /// <summary>What a shortcut starts.</summary>
    public static string Target(string file)
    {
        var link = (IShellLinkW)new ShellLink();
        ((IPersistFile)link).Load(file, 0);
        var path = new System.Text.StringBuilder(1024);
        link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
        Marshal.FinalReleaseComObject(link);
        return path.ToString();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(IntPtr folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(IntPtr arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr file, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}

/// <summary>Only one StashTagger runs at a time, and setup can ask it to close.</summary>
public sealed class OneAtATime(string name = "StashTagger") : IDisposable
{
    private readonly Mutex _running = new(false, $@"Local\{name}");
    private readonly string _close = $@"Local\{name}.Close";
    private EventWaitHandle? _asked;
    private RegisteredWaitHandle? _waiting;
    private bool _mine;

    public bool Take(TimeSpan wait)
    {
        try { return _mine = _running.WaitOne(wait); }
        catch (AbandonedMutexException) { return _mine = true; } // the last one was stopped rather than closed
    }

    /// <summary>Called on another thread when setup wants this one closed.</summary>
    public void WhenAskedToClose(Action close)
    {
        _asked = new EventWaitHandle(false, EventResetMode.AutoReset, _close);
        _waiting = ThreadPool.RegisterWaitForSingleObject(_asked, (_, _) => close(), null, Timeout.Infinite, true);
    }

    /// <summary>Asks the running one to close. Versions before setup existed can't hear it and need closing by hand.</summary>
    public bool TakeOver(TimeSpan wait)
    {
        if (Take(TimeSpan.Zero)) return true;
        if (!EventWaitHandle.TryOpenExisting(_close, out var ask)) return false;
        using (ask) ask.Set();
        return Take(wait);
    }

    public void Dispose()
    {
        _waiting?.Unregister(null);
        _asked?.Dispose();
        if (_mine) _running.ReleaseMutex();
        _running.Dispose();
    }
}
