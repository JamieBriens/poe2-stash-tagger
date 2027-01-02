using System.Globalization;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

/// <summary>Reads the game's copied item text, plain (Ctrl+C) or advanced (Ctrl+Alt+C).</summary>
public static partial class ItemParser
{
    [GeneratedRegex(@"\((-?\d+(?:\.\d+)?)(?:-(-?\d+(?:\.\d+)?))?\)")]
    private static partial Regex Range();

    [GeneratedRegex(@"-?\d+(?:\.\d+)?")]
    private static partial Regex Number();

    [GeneratedRegex(@"^\{(?<head>.*)\}$")]
    private static partial Regex Header();

    [GeneratedRegex(@"\s*\((implicit|rune|enchant|desecrated|fractured|crafted)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    /// <summary>Null when the text isn't an item at all.</summary>
    public static ParsedItem? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var item = new ParsedItem();
        var i = 0;
        var names = new List<string>();
        for (; i < lines.Count && !IsSeparator(lines[i]); i++)
        {
            if (Value(lines[i], "Item Class") is { } c) item.ItemClass = c;
            else if (Value(lines[i], "Rarity") is { } r) item.Rarity = r;
            else names.Add(lines[i]);
        }
        if (item.ItemClass.Length == 0 && item.Rarity.Length == 0) return null;
        if (names.Count > 0) item.Name = names[0];
        item.Base = names.Count > 1 ? names[^1] : item.Name;

        var pastItemLevel = false;
        var itemLevelSection = false;
        (ModKind Kind, int? Tier, string? Name, int Group)? header = null;
        var group = 0;
        for (; i < lines.Count; i++)
        {
            var line = lines[i];
            if (IsSeparator(line))
            {
                header = null;
                if (itemLevelSection) pastItemLevel = true;
                itemLevelSection = false;
                continue;
            }
            if (line.Equals("Corrupted", StringComparison.OrdinalIgnoreCase)) item.Corrupted = true;
            else if (line.Equals("Unidentified", StringComparison.OrdinalIgnoreCase)) item.Unidentified = true;
            else if (line.Equals("Mirrored", StringComparison.OrdinalIgnoreCase)) item.Mirrored = true;
            else if (Header().Match(line) is { Success: true } h)
                header = ReadHeader(h.Groups["head"].Value, ++group, item);
            else if (line.StartsWith('(') && line.EndsWith(')')) continue; // reminder text
            else if (Value(line, "Item Level") is { } level)
            {
                if (int.TryParse(level, out var n)) item.ItemLevel = n;
                itemLevelSection = true;
            }
            else if (Value(line, "Requires") is { } req) item.Requirements = req;
            else if (header == null && Property(line) is { } p)
            {
                if (p.Key == "Level" && item.Requirements.Length == 0) item.Requirements = "Level " + p.Value;
                item.Properties[p.Key] = p.Value;
            }
            else if (header != null || pastItemLevel || Marker().IsMatch(line))
                item.Mods.Add(ReadMod(line, header ?? (ModKind.Explicit, null, null, ++group)));
        }
        return item;
    }

    private static bool IsSeparator(string line) => line.StartsWith("----", StringComparison.Ordinal);

    private static string? Value(string line, string key) =>
        line.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase) ? line[(key.Length + 1)..].Trim() : null;

    private static KeyValuePair<string, string>? Property(string line)
    {
        var colon = line.IndexOf(':');
        return colon > 0 ? new(line[..colon].Trim(), line[(colon + 1)..].Trim()) : null;
    }

    private static (ModKind, int?, string?, int) ReadHeader(string head, int group, ParsedItem item)
    {
        var title = head.Split('—')[0];
        var kind = title.Contains("Implicit") ? ModKind.Implicit
            : title.Contains("Prefix") ? ModKind.Prefix
            : title.Contains("Suffix") ? ModKind.Suffix
            : title.Contains("Rune") ? ModKind.Rune
            : title.Contains("Enchant") ? ModKind.Enchant
            : title.Contains("Unique") ? ModKind.Unique
            : ModKind.Explicit;
        if (kind is ModKind.Prefix or ModKind.Suffix) item.AffixTypesKnown = true;
        var tier = Regex.Match(title, @"\((?:Tier|Rank):\s*(\d+)\)");
        var name = Regex.Match(title, "\"([^\"]*)\"");
        return (kind, tier.Success && int.TryParse(tier.Groups[1].Value, out var t) ? t : null,
            name.Success ? name.Groups[1].Value : null, group);
    }

    private static ModLine ReadMod(string line, (ModKind Kind, int? Tier, string? Name, int Group) head)
    {
        var kind = head.Kind;
        var marker = Marker().Match(line);
        if (marker.Success)
        {
            line = line[..marker.Index];
            kind = marker.Groups[1].Value.ToLowerInvariant() switch
            {
                "implicit" => ModKind.Implicit,
                "rune" => ModKind.Rune,
                "enchant" => ModKind.Enchant,
                _ => kind,
            };
        }
        var fractured = marker.Success && marker.Groups[1].Value.Equals("fractured", StringComparison.OrdinalIgnoreCase);
        var dash = line.IndexOf(" — ", StringComparison.Ordinal); // "— Unscalable Value"
        if (dash > 0) line = line[..dash];
        var ranges = Range().Matches(line)
            .Select(m => new RollRange(Num(m.Groups[1].Value), Num(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value)))
            .ToList();
        var clean = Range().Replace(line, "").Trim();
        var values = Number().Matches(clean).Select(m => Num(m.Value)).ToList();
        return new ModLine(clean, kind, head.Tier, head.Name, values, ranges, head.Group) { Fractured = fractured };
    }

    private static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
}
