using System.Text.Json;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

/// <summary>Everything the hooks need to know about the keys, made from the settings in one go.</summary>
public sealed record KeySet(IReadOnlyDictionary<int, TriggerAction> Bindings, IReadOnlySet<int> Closing, int Inventory)
{
    public static KeySet From(Settings s) => new(
        new Dictionary<int, TriggerAction>
        {
            [InputCodes.Parse(s.ToggleQuadKey)] = TriggerAction.ToggleQuad,
            [InputCodes.Parse(s.ClearKey)] = TriggerAction.Clear,
            [InputCodes.Parse(s.TagKey)] = TriggerAction.Tag,
        },
        s.CloseKeys.Select(InputCodes.Parse).ToHashSet(),
        string.IsNullOrWhiteSpace(s.InventoryKey) ? 0 : InputCodes.Parse(s.InventoryKey)); // 0 is no key at all
}

/// <summary>Choosing another key, and writing it into settings.json without touching the rest of that file.</summary>
public static class KeyChoice
{
    public const string Tag = "tagKey", Clear = "clearKey", Quad = "toggleQuadKey", Inventory = "inventoryKey";

    /// <summary>What settings.json calls a key.</summary>
    public static string Word(int code) => (Keys)code == Keys.MButton ? "Middle" : ((Keys)code).ToString();

    /// <summary>What people call it.</summary>
    public static string Name(string word) => word.Trim().ToLowerInvariant() switch
    {
        "" => "Off", "xbutton1" => "Side button (M4)", "xbutton2" => "Side button (M5)", "middle" or "mbutton" => "Middle button",
        ['d', >= '0' and <= '9' and var digit] => digit.ToString(),
        _ => word.Trim(),
    };

    /// <summary>Why this key can't be had for that, or null.</summary>
    public static string? Problem(Settings s, string what, int code)
    {
        if ((Keys)code is Keys.None or Keys.LButton or Keys.RButton) return "The left and right mouse buttons are the game's.";
        if (!InputCodes.MayLeave(code)) return "That key can't be used by itself.";
        foreach (var (other, word, use) in new[]
            { (Tag, s.TagKey, "labels items"), (Clear, s.ClearKey, "clears the labels"), (Quad, s.ToggleQuadKey, "changes the grid type"), (Inventory, s.InventoryKey, "opens the inventory") })
            if (other != what && word.Trim().Length > 0 && InputCodes.Parse(word) == code) return $"{Name(word)} already {use}.";
        return s.CloseKeys.Any(k => InputCodes.Parse(k) == code) ? $"{Name(Word(code))} already closes the stash or changes tab." : null;
    }

    /// <summary>The file's text with one value changed: comments and everything else stay as they were.</summary>
    /// <exception cref="InvalidDataException">The file isn't readable enough to do that safely.</exception>
    public static string Write(string json, string name, object value)
    {
        var text = JsonSerializer.Serialize(value);
        var found = Regex.Matches(json, $"\"{Regex.Escape(name)}\"\\s*:\\s*(?<value>\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"|[\\w.+-]+)", RegexOptions.IgnoreCase)
            .Where(m => !json[(json.LastIndexOf('\n', m.Index) + 1)..m.Index].Contains("//")).LastOrDefault(); // the last one counts
        string changed;
        if (found != null)
        {
            var old = found.Groups["value"];
            changed = json[..old.Index] + text + json[(old.Index + old.Length)..];
        }
        else
        {
            var open = Regex.Match(json, @"\A(?:\s|//[^\n]*(?:\n|\z)|/\*.*?\*/)*\{", RegexOptions.Singleline);
            if (!open.Success) throw new InvalidDataException("settings.json can't be read, so nothing was changed.");
            var end = open.Index + open.Length;
            changed = json[..end] + $"\n  \"{name}\": {text}" + (json[end..].TrimStart().StartsWith('}') ? "\n" : ",") + json[end..];
        }
        try
        {
            var property = typeof(Settings).GetProperties().Single(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (Equals(property.GetValue(Settings.Parse(changed)), value)) return changed;
        }
        catch (JsonException) { }
        throw new InvalidDataException("settings.json has a mistake in it, so nothing was changed.");
    }
}
