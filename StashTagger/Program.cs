using StashTagger.Core;
using StashTagger.Setup;

namespace StashTagger;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--demo") return RunDemo(args);
        if (args is ["--filters-picture", var picture]) return PictureFilters(picture);
        if (args is ["--search", var item, var report]) return SearchOnce(item, report);
        if (args is ["--update"]) return Update();
        if (args is ["--uninstall"]) return Uninstall();
        // Anything else unknown must not fall through into live mode.
        if (args.Length > 0) return 2;

        ApplicationConfiguration.Initialize();
        var program = Environment.ProcessPath!;
        if (Path.GetFileName(program).Contains("Setup", StringComparison.OrdinalIgnoreCase)) return RunSetup(program);
        using var single = new OneAtATime();
        if (!single.Take(TimeSpan.FromSeconds(3))) // the last one may still be closing
        {
            MessageBox.Show("StashTagger is already running. Right-click its tray icon and choose Exit first, then start this one.", "StashTagger");
            return 0;
        }
        using var app = new Win32.TrayApp();
        single.WhenAskedToClose(app.CloseSoon);
        Application.Run(app);
        return 0;
    }

    private const string StillRunning = "StashTagger is still running. Right-click its tray icon, choose Exit, then try again.";

    private static int RunSetup(string program)
    {
        var places = InstallPlaces.Real;
        UI.SetupWindow.ToInstall(Updates.Name, places, (desktop, startup) => PutAndStart(program, places, desktop, startup)).ShowDialog();
        return 0;
    }

    /// <summary>Started by the running StashTagger after the user chose Update.</summary>
    private static int Update()
    {
        ApplicationConfiguration.Initialize();
        var places = InstallPlaces.Real;
        if (PutAndStart(Environment.ProcessPath!, places, null, null) is not { } problem) return 0;
        MessageBox.Show("The update didn't work, so you still have the version from before.\n\n" + problem, "StashTagger");
        if (File.Exists(places.Exe)) Start(places.Exe);
        return 1;
    }

    private static string? PutAndStart(string program, InstallPlaces places, bool? desktop, bool? startup)
    {
        try
        {
            using (var single = new OneAtATime())
            {
                if (!single.TakeOver(TimeSpan.FromSeconds(20))) return StillRunning;
                Install.Put(program, Updates.Name, places, desktop, startup);
            }
            Start(places.Exe);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException) { return e.Message; }
    }

    private static void Start(string exe) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false })?.Dispose();

    private static int Uninstall()
    {
        ApplicationConfiguration.Initialize();
        var places = InstallPlaces.Real;
        UI.SetupWindow.ToRemove((data, _) =>
        {
            try
            {
                using var single = new OneAtATime();
                if (!single.TakeOver(TimeSpan.FromSeconds(20))) return StillRunning;
                if (data && Directory.Exists(AppOptions.DataFolder))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(AppOptions.DataFolder,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Install.Remove(places)?.Dispose();
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
                or System.ComponentModel.Win32Exception or OperationCanceledException) { return e.Message; }
        }).ShowDialog();
        return 0;
    }

    /// <summary>Draws the filter window to a file, off screen: no hooks, and none of the user's own sets.</summary>
    private static int PictureFilters(string file)
    {
        var store = new FilterStore(Path.Combine(Path.GetTempPath(), "StashTagger-no-such-folder"));
        var window = new UI.FilterWindow(store, () => null, () => { }, store.Sets[1])
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false,
        };
        window.Use(new UI.GeneralSettings
        {
            Options = new AppOptions(), Settings = new Settings(), Change = (_, _) => { }, Save = () => { }, Version = Updates.Name, ChooseTests = _ => { }, Check = () => { }, OpenFile = () => { },
        });
        window.Show();
        window.Show(Verdict.Check, 0);
        window.SavePicture(file);
        window.Close();
        return 0;
    }

    /// <summary>One market search for an item's copied text in a file, with the results written to another. For checking the search by itself.</summary>
    private static int SearchOnce(string item, string report)
    {
        if (ItemParser.Parse(File.ReadAllText(item)) is not { } parsed) return 2;
        var options = TradeOptions.Fresh();
        var stats = Trade.Stats(parsed, new FilterStore(Path.Combine(Path.GetTempPath(), "StashTagger-no-such-folder")).Active, options);
        var queries = Trade.Queries(parsed, stats, options);
        using var site = new Win32.TradeSite();
        using var done = new ManualResetEventSlim();
        TradeResult? result = null;
        new TradeSearch(site, () => DateTime.UtcNow, time => Task.Delay(time)).Ask(new TradeAsk
        {
            Query = queries.First, Wider = queries.Wider, Plainer = queries.Plainer, League = options.League, Done = r => { result = r; done.Set(); },
        });
        if (!done.Wait(TimeSpan.FromMinutes(1))) return 1;
        File.WriteAllLines(report, [.. stats.Where(s => s.Picked).Select(s => $"picked: {s.Name} {s.Min}"), $"problem: {result!.Problem}", $"plainer: {result.Plainer}", $"total: {result.Total}",
            $"label: {(result.Listings.Count > 0 ? options.Shown(result.Listings, options.Judge(result.Listings, result.Plainer)) + (result.Plainer ? "+" : "") : "none")}",
            .. result.Listings.Select(l => $"{l.Price} [{l.Listed:MM-dd HH:mm}]: {string.Join(", ", l.Mods)}")]);
        return result.Problem == null ? 0 : 1;
    }

    private static int RunDemo(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("usage: StashTagger --demo <image.png> <out.png> [cells.json]");
            return 2;
        }
        var cells = args.Length > 3 ? args[3]
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "demo-cells.json");
        try
        {
            Demo.Run(args[1], args[2], cells);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
