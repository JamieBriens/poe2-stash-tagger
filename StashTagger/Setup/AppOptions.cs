using System.Text.Json;
using StashTagger.Core;

namespace StashTagger.Setup;

/// <summary>What the tray menu remembers, and where the user's own files are.</summary>
public sealed class AppOptions
{
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Offer test versions too. Until it is chosen, whoever runs a test version gets the next one.</summary>
    public bool? TestVersions { get; set; }
    /// <summary>Label currency in the inventory that has a stash tab of its own.</summary>
    public bool StashLabels { get; set; } = true;
    /// <summary>Also after a click in a town or hideout, as that is how the stash is opened.</summary>
    public bool StashLabelsOnClick { get; set; } = true;
    /// <summary>Values beside the rewards of an expedition stone.</summary>
    public bool RewardValues { get; set; } = true;
    /// <summary>The list of keys beside the mouse.</summary>
    public bool KeyHints { get; set; } = true;
    /// <summary>The kinds there is no tab for.</summary>
    public List<string> NoTabFor { get; set; } = [];

    public bool WantsTests(Number running) => TestVersions ?? running.IsTest;

    public bool HasTab(string kind) => StashLabels && NoTabFor?.Contains(kind) != true;

    /// <summary>The user's own files. Installing and updating never touch this folder.</summary>
    public static string DataFolder => Path.GetDirectoryName(FilterStore.DefaultFolder)!;
    private static string File_ => Path.Combine(DataFolder, "app.json");

    public static AppOptions Load()
    {
        try { return JsonSerializer.Deserialize<AppOptions>(File.ReadAllText(File_), JsonFiles.Options) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(File_, JsonSerializer.Serialize(this, JsonFiles.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // used for this run anyway
    }

    /// <summary>A settings.json beside the program wins; otherwise the user's own, made from the standard one the first time.</summary>
    public static string SettingsFile(string programFolder, string dataFolder)
    {
        var beside = Path.Combine(programFolder, "settings.json");
        if (File.Exists(beside)) return beside;
        var own = Path.Combine(dataFolder, "settings.json");
        if (File.Exists(own)) return own;
        Directory.CreateDirectory(dataFolder);
        using var standard = typeof(AppOptions).Assembly.GetManifestResourceStream("settings.json")!;
        using var file = File.Create(own);
        standard.CopyTo(file);
        return own;
    }
}
