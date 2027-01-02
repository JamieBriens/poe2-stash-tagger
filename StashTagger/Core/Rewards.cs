using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

public sealed record TextLine(string Text, RectangleF At);

public interface ITextReader
{
    /// <summary>The lines of text in part of a picture, placed as in the whole picture. Empty if it can't read.</summary>
    /// <param name="enlarge">How many times bigger to look at it.</param>
    IReadOnlyList<TextLine> Read(PixelImage image, Rectangle area, int enlarge);
}

/// <summary>One row of the list of rewards on an expedition stone.</summary>
/// <param name="Count">0 when the number in front couldn't be read: the value is then for one.</param>
/// <param name="Value">In exalted orbs, for all of them together; null when it isn't known.</param>
public sealed record Reward(int Count, string Name, RectangleF At, double? Value = null, string Shown = "...", bool Best = false)
{
    /// <summary>The name as it was read the second time.</summary>
    public string Again { get; init; } = "";
}

/// <summary>The Runeshape Combinations panel: light rows with runes on the left and what they give on the right.</summary>
public static class RewardPanel
{
    // Everything in parts of the picture's height: the game scales its panels by that and keeps this one at the left edge.
    private static readonly RectangleF Lines = new(0.045f, 0.137f, 0.47f, 0.535f);
    public const float TextRight = 0.4965f, PanelRight = 0.5075f;

    /// <summary>A quick look at where the first row would be: a light strip with something darker under it. A row with many runes is two or three lines high.</summary>
    public static bool Likely(PixelImage image)
    {
        var h = image.Height;
        if (image.Width < h * 0.6) return false;
        (int R, int G, int B) Typical(double top, double bottom)
        {
            var all = new List<(int R, int G, int B)>();
            for (var y = (int)(top * h); y <= (int)(bottom * h); y += 2)
                for (var x = (int)(0.21 * h); x < (int)(0.495 * h); x += 3) all.Add(image.Rgb(x, y));
            all.Sort((a, b) => (a.R + a.G + a.B).CompareTo(b.R + b.G + b.B));
            return all[all.Count * 6 / 10]; // past the letters, which are dark
        }
        var row = Typical(0.147, 0.171);
        var under = new[] { Typical(0.1795, 0.1815), Typical(0.2105, 0.2125), Typical(0.2415, 0.2435) }.MinBy(c => c.R + c.G + c.B);
        return row.R + row.G + row.B > 1.3 * (under.R + under.G + under.B) && row.R + row.G + row.B > 240
            && row.R >= row.G && row.G > row.B && row.R - row.B is > 8 and < 90;
    }

    // "1x" in front. The reader takes the game's 1 for a capital I or a small L, and sees specks around it.
    private static readonly Regex Front = new(@"^[^\p{L}\d|]*([0-9IlO|]{1,4})[.,']?\s?[xX×kK]\W*\s*(?=\p{Lu})");
    private static readonly Regex Unclear = new(@"^\S{0,3}[xX×kK]\W*\s+(?=\p{Lu})|^[^\p{L}]+");

    private static (int Count, bool Any, string Name) Parse(string text)
    {
        text = text.Trim();
        if (Front.Match(text) is { Success: true } m && int.TryParse(Regex.Replace(m.Groups[1].Value, "[Il|]", "1").Replace('O', '0'), out var count) && count > 0)
            return (count, true, text[m.Length..].Trim());
        var unclear = Unclear.Match(text);
        return (0, unclear.Success && unclear.Value.Trim().Length > 1, text[unclear.Length..].Trim());
    }

    /// <summary>The rows, top to bottom. Empty when this isn't the panel after all.</summary>
    public static IReadOnlyList<Reward> Read(PixelImage image, ITextReader reader)
    {
        var h = image.Height;
        var whole = new Rectangle(0, 0, image.Width, h);
        Rectangle Part(float top, float height) => Rectangle.Intersect(Rectangle.Round(new RectangleF(Lines.X * h, top * h, Lines.Width * h, height * h)), whole);
        bool IsRow(TextLine line) => Math.Abs(line.At.Right / h - TextRight) < 0.012; // all of them end at the same place
        // Each row by itself and closer as well: the small number in front is easily misread.
        var rows = reader.Read(image, Part(Lines.Y, Lines.Height), h < 1000 ? 2 : 1).Where(IsRow).OrderBy(l => l.At.Y).ToList().AsParallel().AsOrdered().Select(line =>
        {
            var middle = (line.At.Y + line.At.Height / 2) / h;
            var seen = new List<(int Count, bool Any, string Name)> { Parse(line.Text) };
            int Sure() => seen.Where(s => s.Count > 0).GroupBy(s => s.Count).FirstOrDefault(g => g.Count() > 1)?.Key ?? 0;
            foreach (var enlarge in new[] { 2, 3, 4 })
            {
                if (Sure() > 0 && seen.Count > 1) break;
                if (reader.Read(image, Part(middle - 0.0175f, 0.035f), h < 1000 ? enlarge + 1 : enlarge).FirstOrDefault(IsRow) is { } close) seen.Add(Parse(close.Text));
            }
            var name = seen[0].Name;
            return (Any: seen.Any(s => s.Any), Row: new Reward(Sure(), name, line.At) { Again = seen.Select(s => s.Name).FirstOrDefault(n => n != name) ?? "" });
        }).Where(r => r.Row.Name.Count(char.IsLetter) > 2).ToList();
        return rows.Any(r => r.Any) ? [.. rows.Select(r => r.Row)] : [];
    }
}

/// <summary>
/// What currency is worth, from poe.ninja, which takes it from the game's own currency exchange. Asked for one kind of
/// currency at a time, only when a reward is on the screen that needs it, and then kept for an hour.
/// </summary>
public sealed class CurrencyValues(ITradeSite site, Func<DateTime> now)
{
    private static readonly string[] Kinds =
        ["Currency", "Expedition", "Runes", "Verisium", "Essences", "Fragments", "Ritual", "Breach", "Delirium", "Abyss", "UncutGems", "SoulCores", "Idols", "LineageSupportGems"];
    private static readonly TimeSpan Keep = TimeSpan.FromHours(1), Pause = TimeSpan.FromMinutes(5);

    public sealed record Page(DateTime At, double Divine, Dictionary<string, double> Values);
    private sealed record Memory(DateTime PausedUntil, Dictionary<string, Page>? Pages);

    private Dictionary<string, Page> _pages = [];
    private DateTime _pausedUntil;
    private Action<string>? _save;

    /// <summary>Keeps the lists somewhere that outlives a restart, so restarting doesn't ask for them again.</summary>
    public void KeepIn(string? saved, Action<string> save)
    {
        _save = save;
        if (saved == null) return;
        try
        {
            if (JsonSerializer.Deserialize<Memory>(saved) is not { } memory) return;
            // A time still to come means the clock was changed.
            _pages = (memory.Pages ?? []).Where(p => p.Value is { Values: not null } && p.Value.At <= now() && now() - p.Value.At < Keep).ToDictionary();
            _pausedUntil = memory.PausedUntil < now().Add(Pause) ? memory.PausedUntil : now().Add(Pause);
        }
        catch (JsonException) { }
    }

    private void Save() => _save?.Invoke(JsonSerializer.Serialize(new Memory(_pausedUntil, _pages)));

    /// <summary>Fills in the values, handing over what is known after each step. The last time, nothing is left at "...".</summary>
    public async Task Fill(IReadOnlyList<Reward> rewards, string league, Action<IReadOnlyList<Reward>> known)
    {
        var failed = false;
        foreach (var kind in Kinds)
        {
            if (await Get(league.Trim(), kind) is not { } page) { failed = true; break; }
            rewards = [.. rewards.Select(r => r.Value == null && (Find(page, r.Name) ?? Find(page, r.Again)) is { } each
                ? r with { Value = each * Math.Max(1, r.Count), Shown = Text(each * Math.Max(1, r.Count), page.Divine) + (r.Count == 0 ? " each" : "") } : r)];
            if (rewards.All(r => r.Value != null)) break;
            known(Mark(rewards));
        }
        known(Mark([.. rewards.Select(r => r.Value == null ? r with { Shown = failed ? "?" : "-" } : r)]));
    }

    private static IReadOnlyList<Reward> Mark(IReadOnlyList<Reward> rewards)
    {
        var most = rewards.Max(r => r.Value);
        return rewards.Count < 2 ? rewards : [.. rewards.Select(r => r with { Best = r.Value != null && r.Value == most })];
    }

    public static string Text(double exalted, double divine)
    {
        var (amount, coin) = divine > 0 && exalted >= divine ? (exalted / divine, "div") : (exalted, "ex");
        return (amount < 0.1 ? "<0.1" : amount.ToString(amount < 10 ? "0.#" : "0", CultureInfo.InvariantCulture)) + " " + coin;
    }

    // Ten shards make one orb, so a shard is never worth more than a tenth of it, whatever a few odd trades say.
    private static readonly Dictionary<string, string> Shards = new()
    {
        ["Transmutation Shard"] = "Orb of Transmutation", ["Regal Shard"] = "Regal Orb", ["Chance Shard"] = "Orb of Chance", ["Artificer's Shard"] = "Artificer's Orb",
    };

    /// <summary>What a currency tab is worth, in words. Stacks that couldn't be read or have no known value are counted, never passed over in silence.</summary>
    public async Task<string> Total(IReadOnlyList<Stack> stacks, string league)
    {
        if (await Get(league.Trim(), "Currency") is not { } page) return "No values from poe.ninja right now: try again in a few minutes";
        double? Each(string name)
        {
            double? Listed(string n) => n == "Exalted Orb" ? 1 : page.Values.TryGetValue(Plain(n), out var v) ? v : null;
            return Shards.TryGetValue(name, out var orb) && Listed(orb) / 10 is { } most ? Math.Min(Listed(name) ?? most, most) : Listed(name);
        }
        var worth = stacks.Select(s => s.Count > 0 && s.Name.Length > 0 ? Each(s.Name) * s.Count : null).ToList();
        var (total, without) = (worth.Sum() ?? 0, worth.Count(w => w == null));
        var text = "Currency tab: " + (total < 10 ? Text(total, 0) : total.ToString("#,0", CultureInfo.InvariantCulture) + " ex");
        if (page.Divine > 0 && total >= page.Divine) text += $" ({Text(total, page.Divine)})";
        return text + (without == 0 ? "" : $", without {without} {(without == 1 ? "stack" : "stacks")} it couldn't count");
    }

    /// <summary>What one stack is worth on the currency exchange. Its name was copied, so only exactly that name counts.</summary>
    /// <returns>What to put on the label, or null without a value, and the line to go with it.</returns>
    public async Task<(string? Shown, string Status)> Of(ParsedItem item, string league)
    {
        // Uncut gems have a price for each level.
        var level = item.Properties.GetValueOrDefault("Level", "").Split(' ')[0];
        string[] names = level.Length > 0 && !item.Name.Contains("Level") ? [item.Name, $"{item.Name} (Level {level})"] : [item.Name];
        var count = int.TryParse(item.Properties.GetValueOrDefault("Stack Size", "1").Split('/')[0].Replace(",", "").Replace(".", ""), out var n) && n > 0 ? n : 1;
        // Where it is most likely listed comes first, so most items need one list. Any other gem isn't traded there.
        string[] kinds = StashTabs.KindOf(item) switch
        {
            "Gems" => [item.Name.StartsWith("Uncut") ? "UncutGems" : "LineageSupportGems"],
            "Runes and soul cores" => ["Runes", "SoulCores", "Idols", .. Kinds],
            "Fragments and keys" => ["Fragments", .. Kinds],
            { } kind when Kinds.Contains(kind) => [kind, .. Kinds],
            _ => Kinds,
        };
        foreach (var kind in kinds.Distinct())
        {
            if (await Get(league.Trim(), kind) is not { } page) return ("?", "No values from poe.ninja right now: try again in a few minutes");
            double? Listed(string name) => name == "Exalted Orb" ? 1 : page.Values.TryGetValue(Plain(name), out var v) ? v : null;
            if (names.Select(Listed).FirstOrDefault(v => v != null) is not { } each) continue;
            if (Shards.TryGetValue(item.Name, out var orb) && Listed(orb) / 10 is { } most) each = Math.Min(each, most);
            var all = Text(each * count, page.Divine);
            return (all, $"{item.Name}: {all} on the currency exchange{(count > 1 ? $" for {count}, {Text(each, page.Divine)} each" : "")}");
        }
        return (null, $"{item.Name}: no known value on the currency exchange");
    }

    private async Task<Page?> Get(string league, string kind)
    {
        var key = league + "\n" + kind;
        if (_pages.TryGetValue(key, out var old) && now() - old.At < Keep) return old;
        if (now() < _pausedUntil) return old;
        try
        {
            var reply = await site.Send($"https://poe.ninja/poe2/api/economy/exchange/current/overview?league={Uri.EscapeDataString(league)}&type={kind}", null);
            if (reply.Status == 200 && Read(reply.Body) is { } page)
            {
                _pages[key] = page;
                Save();
                return page;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException) { }
        _pausedUntil = now().Add(Pause); // never asked again at once
        Save();
        return old;
    }

    private Page? Read(string body)
    {
        var all = JsonNode.Parse(body);
        if ((double?)all?["core"]?["rates"]?["exalted"] is not { } divine || (string?)all["core"]!["primary"] != "divine" || !(divine > 0)) return null;
        var names = (all["items"] as JsonArray ?? []).Concat(all["core"]!["items"] as JsonArray ?? [])
            .Select(i => (Id: (string?)i?["id"], Name: (string?)i?["name"])).Where(i => i.Id != null && i.Name != null).DistinctBy(i => i.Id).ToDictionary(i => i.Id!, i => i.Name!);
        var values = new Dictionary<string, double>();
        foreach (var line in all["lines"] as JsonArray ?? [])
            if ((string?)line?["id"] is { } id && names.TryGetValue(id, out var name) && (double?)line["primaryValue"] is { } value and > 0) values[Plain(name)] = value * divine;
        return new Page(now(), divine, values);
    }

    /// <summary>Letters and numbers only, with what the reader mixes up made the same.</summary>
    private static string Plain(string name)
    {
        name = Regex.Replace(name.ToLowerInvariant(), @"level\W*([0-9il|nu]+)\W*$", m => "level" + Regex.Replace(Regex.Replace(m.Groups[1].Value, "[nu]", "11"), "[il|]", "1"));
        return Regex.Replace(Regex.Replace(name, @"0(?=\p{L})|(?<=\p{L})0", "o"), @"[^\p{L}\d]", "").Replace("vv", "w");
    }

    /// <summary>A letter or two may have been misread. Never a number, and never when two names are as close.</summary>
    private static double? Find(Page page, string read)
    {
        var plain = Plain(read);
        if (page.Values.TryGetValue(plain, out var exact)) return exact;
        string Digits(string s) => string.Concat(s.Where(char.IsDigit));
        var near = page.Values.Where(v => Math.Abs(v.Key.Length - plain.Length) <= 2 && Digits(v.Key) == Digits(plain))
            .Select(v => (Exalted: v.Value, Far: Distance(v.Key, plain), v.Key.Length)).Where(v => v.Far <= Math.Clamp(v.Length / 8, 1, 2)).OrderBy(v => v.Far).Take(2).ToList();
        return near.Count == 0 || near.Count == 2 && near[0].Far == near[1].Far ? null : near[0].Exalted;
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var (corner, _) = (row[0], row[0] = i);
            for (var j = 1; j <= b.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }
}
