namespace StashTagger.Core;

/// <summary>
/// The filter sets: the built-in one, which can only be copied, and the user's own, one file each so they can be
/// shared. Kept outside the program folder so an update never touches them.
/// </summary>
public sealed class FilterStore
{
    private readonly string _folder;
    private readonly Action<string> _delete;
    private readonly List<FilterSet> _sets = [];

    public FilterStore(string folder, Action<string>? delete = null)
    {
        (_folder, _delete) = (folder, delete ?? File.Delete);
        Reload();
    }

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StashTagger", "filters");

    public string Folder => _folder;
    public IReadOnlyList<FilterSet> Sets => _sets;
    public FilterSet Active { get; private set; } = new();
    /// <summary>Files that couldn't be read. They are left alone.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>For every set. Most people only craft on white and blue items.</summary>
    public CraftLimit CraftUpTo { get; private set; } = CraftLimit.Magic;

    public void CraftOn(CraftLimit upTo)
    {
        CraftUpTo = upTo;
        foreach (var set in _sets) set.CraftUpTo = upTo;
        Directory.CreateDirectory(_folder);
        File.WriteAllText(CraftFile, upTo.ToString());
    }

    private string CraftFile => Path.Combine(_folder, "craft.txt");
    private string ActiveFile => Path.Combine(_folder, "active.txt");

    public void Reload()
    {
        var problems = new List<string>();
        _sets.Clear();
        _sets.AddRange([BuiltIn(), BuiltIn("build-filters.json")]);
        if (Directory.Exists(_folder))
            foreach (var file in Directory.GetFiles(_folder, "*.json").Order())
                try
                {
                    var set = FilterSet.Parse(File.ReadAllText(file));
                    set.File = file;
                    set.Name = Unique(set.Name.Trim().Length > 0 ? set.Name.Trim() : Path.GetFileNameWithoutExtension(file));
                    _sets.Add(set);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    problems.Add($"{Path.GetFileName(file)}: {e.Message}");
                }
        Problems = problems;
        CraftUpTo = File.Exists(CraftFile) && Enum.TryParse<CraftLimit>(File.ReadAllText(CraftFile).Trim(), true, out var upTo) && Enum.IsDefined(upTo) ? upTo : CraftLimit.Magic;
        foreach (var set in _sets) set.CraftUpTo = CraftUpTo;
        var wanted = File.Exists(ActiveFile) ? File.ReadAllText(ActiveFile).Trim() : "";
        Active = _sets.FirstOrDefault(s => Same(s.Name, wanted)) ?? _sets[0];
    }

    public static FilterSet BuiltIn(string file = "standard-filters.json")
    {
        using var stream = typeof(FilterStore).Assembly.GetManifestResourceStream(file)!;
        using var reader = new StreamReader(stream);
        var set = FilterSet.Parse(reader.ReadToEnd());
        set.BuiltIn = true;
        return set;
    }

    public void Use(FilterSet set)
    {
        Active = set;
        Directory.CreateDirectory(_folder);
        File.WriteAllText(ActiveFile, set.Name);
    }

    public FilterSet Duplicate(FilterSet set)
    {
        var copy = FilterSet.Copy(set);
        copy.Name = Unique(set.Name + " copy");
        copy.CraftUpTo = CraftUpTo;
        Save(copy);
        _sets.Add(copy);
        return copy;
    }

    /// <summary>Adds someone else's set as a new one. Never replaces a set or makes it active.</summary>
    public FilterSet Import(string file)
    {
        if (new FileInfo(file).Length > 1_000_000) throw new IOException("That file is too big to be a filter set.");
        FilterSet set;
        try { set = FilterSet.Parse(File.ReadAllText(file)); }
        catch (System.Text.Json.JsonException e) { throw new IOException($"That isn't a filter set StashTagger can read: {e.Message}"); }
        if (set.Filters.Count == 0) throw new IOException("That file has no filters in it.");
        var name = set.Name.Trim().Length > 0 ? set.Name.Trim() : Path.GetFileNameWithoutExtension(file);
        set.Name = Unique(name.Length > 80 ? name[..80] : name);
        set.CraftUpTo = CraftUpTo;
        Save(set);
        _sets.Add(set);
        return set;
    }

    public void Rename(FilterSet set, string name)
    {
        if (set.BuiltIn || name.Trim().Length == 0 || name.Trim() == set.Name) return;
        set.Name = Unique(name.Trim(), set);
        Save(set);
        if (set == Active) Use(set);
    }

    public void Delete(FilterSet set)
    {
        if (set.BuiltIn) return;
        if (set.File != null && File.Exists(set.File)) _delete(set.File);
        _sets.Remove(set);
        if (set == Active) Use(_sets[0]);
    }

    /// <summary>Written beside the old file and swapped in, so a crash can't leave half a set.</summary>
    public void Save(FilterSet set)
    {
        if (set.BuiltIn) return;
        Directory.CreateDirectory(_folder);
        set.File ??= FreeFile(set.Name);
        var draft = set.File + ".tmp";
        File.WriteAllText(draft, set.ToJson());
        File.Move(draft, set.File, true);
    }

    public static string SafeName(string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        return safe.Length == 0 ? "filters" : safe;
    }

    private string FreeFile(string name)
    {
        var safe = SafeName(name);
        var file = Path.Combine(_folder, safe + ".json");
        for (var n = 2; File.Exists(file); n++) file = Path.Combine(_folder, $"{safe} {n}.json");
        return file;
    }

    private string Unique(string name, FilterSet? self = null)
    {
        var result = name;
        for (var n = 2; _sets.Any(s => s != self && Same(s.Name, result)); n++) result = $"{name} {n}";
        return result;
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
