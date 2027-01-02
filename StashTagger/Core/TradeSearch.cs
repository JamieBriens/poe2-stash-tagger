using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

public sealed record SiteReply(int Status, string Body, Func<string, string?> Header);

public interface ITradeSite
{
    /// <summary>A GET, or a POST of JSON when there is a body. Throws HttpRequestException or TaskCanceledException when there is no answer.</summary>
    Task<SiteReply> Send(string url, string? json);
}

public sealed record Listing(double Amount, string Currency, string Name, IReadOnlyList<string> Mods, DateTimeOffset? Listed)
{
    public string Price => $"{Amount.ToString("0.##", CultureInfo.InvariantCulture)} {Short(Currency)}";

    private static string Short(string currency) => currency switch
    {
        "exalted" => "ex", "transmute" => "trans", "divine" => "div", "chaos" => "chaos", "regal" => "regal", "annul" => "annul", "mirror" => "mirror",
        _ => currency.Replace('-', ' '),
    };
}

/// <summary>Problem is null when the site answered, even with nothing for sale.</summary>
public sealed record TradeResult(IReadOnlyList<Listing> Listings, int Total, string? Id, string? Problem = null)
{
    /// <summary>Found with fewer stats than asked for: the item is worth at least this.</summary>
    public bool Plainer { get; init; }
    /// <summary>The site won't do a search this long. A shorter one is fine.</summary>
    public bool TooComplex { get; init; }
}

public sealed class TradeAsk
{
    public required string Query { get; init; }
    public required string League { get; init; }
    /// <summary>Tried in turn while fewer than three are found.</summary>
    public IReadOnlyList<string> Wider { get; init; } = [];
    /// <summary>Tried last, when nothing at all is found.</summary>
    public string? Plainer { get; init; }
    public TradeResult? Before { get; init; }
    public bool IsPlainer { get; init; }
    /// <summary>Lower goes first; equals go in the order they were asked.</summary>
    public int Turn { get; init; }
    public Func<bool> Wanted { get; init; } = () => true;
    public Action<TimeSpan> Waiting { get; init; } = _ => { };
    public required Action<TradeResult> Done { get; init; }
}

/// <summary>
/// Keeps one kind of request well under the site's limits: at most half of what it allows in each window. The limits
/// and the counts come from its own replies, so searches made in a browser at home count too.
/// </summary>
public sealed class RateBudget(Func<DateTime> now, string limits)
{
    public const double Share = 0.5;

    private readonly Dictionary<int, (int Max, List<DateTime> Sent)> _windows = Parse(limits).ToDictionary(x => x[1], x => (x[0], new List<DateTime>()));
    private DateTime _closedUntil;

    public sealed record Window(int Seconds, int Max, List<DateTime> Sent);
    public sealed record Memory(List<Window> Windows, DateTime ClosedUntil);

    public Memory Remember() => new([.. _windows.Select(w => new Window(w.Key, w.Value.Max, [.. w.Value.Sent]))], _closedUntil);

    /// <summary>Carries on from before a restart, so restarting never earns extra searches.</summary>
    public void Recall(Memory? memory)
    {
        var at = now();
        foreach (var w in memory?.Windows ?? [])
            if (w is { Seconds: > 0, Max: > 0, Sent: not null })
                _windows[w.Seconds] = (w.Max, [.. w.Sent.Where(t => t <= at)]); // a later time means the clock was changed
        if (memory != null && memory.ClosedUntil > _closedUntil) _closedUntil = memory.ClosedUntil < at.AddDays(1) ? memory.ClosedUntil : at.AddDays(1);
    }

    private static IEnumerable<int[]> Parse(string? text) => (text ?? "").Split(',')
        .Select(part => part.Split(':').Select(n => int.TryParse(n, out var v) ? v : -1).ToArray())
        .Where(p => p.Length == 3 && p.All(n => n >= 0) && p[1] > 0);

    public TimeSpan Wait()
    {
        var at = now();
        var until = _closedUntil;
        foreach (var (seconds, (max, sent)) in _windows)
        {
            // One second spare, in case their clock and ours disagree.
            sent.RemoveAll(t => at - t >= TimeSpan.FromSeconds(seconds + 1));
            var allowed = Math.Max(1, (int)(max * Share));
            if (sent.Count < allowed) continue;
            var free = sent.Order().ElementAt(sent.Count - allowed).AddSeconds(seconds + 1);
            if (free > until) until = free;
        }
        return until > at ? until - at : TimeSpan.Zero;
    }

    public void Sent()
    {
        foreach (var (_, sent) in _windows.Values) sent.Add(now());
    }

    public void Close(TimeSpan time)
    {
        if (now() + time > _closedUntil) _closedUntil = now() + time;
    }

    /// <summary>Takes over the limits the site reports, and its count where it is higher than ours.</summary>
    public void Learn(Func<string, string?> header)
    {
        foreach (var rule in (header("X-Rate-Limit-Rules") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var limit in Parse(header($"X-Rate-Limit-{rule}")))
            {
                var (max, sent) = _windows.TryGetValue(limit[1], out var had) ? had : (limit[0], [now()]);
                _windows[limit[1]] = (limit[0], sent);
            }
            foreach (var state in Parse(header($"X-Rate-Limit-{rule}-State")))
            {
                if (state[2] > 0) Close(TimeSpan.FromSeconds(state[2] + 1));
                if (!_windows.TryGetValue(state[1], out var window)) continue;
                while (window.Sent.Count < state[0]) window.Sent.Add(now());
            }
        }
    }
}

/// <summary>
/// Searches the trade site for prices, one at a time and only for items the user pressed on. Anything the site doesn't
/// like stops all searches for a while; nothing is ever sent again by itself.
/// </summary>
public sealed class TradeSearch(ITradeSite site, Func<DateTime> now, Func<TimeSpan, Task> delay)
{
    private const string Home = "https://www.pathofexile.com/api/trade2/";
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);

    private readonly LinkedList<TradeAsk> _queue = [];
    private readonly Dictionary<string, (DateTime At, TradeResult Result)> _known = [];
    private readonly RateBudget _search = new(now, "5:10:60,15:60:300,30:300:1800,300:21600:3600");
    private readonly RateBudget _fetch = new(now, "12:4:10,16:12:300,50:300:300,1000:21600:1800");
    private DateTime _pausedUntil;
    private string _why = "";
    private bool _running;
    private Action<string>? _save;

    private sealed record Memory(RateBudget.Memory? Search, RateBudget.Memory? Fetch, DateTime PausedUntil, string? Why);

    /// <summary>Keeps the counts and any pause somewhere that outlives a restart.</summary>
    public void KeepIn(string? saved, Action<string> save)
    {
        _save = save;
        if (saved == null) return;
        try
        {
            if (JsonSerializer.Deserialize<Memory>(saved) is not { } memory) return;
            _search.Recall(memory.Search);
            _fetch.Recall(memory.Fetch);
            (_pausedUntil, _why) = (memory.PausedUntil < now().AddDays(1) ? memory.PausedUntil : now().AddDays(1), memory.Why ?? "");
        }
        catch (JsonException) { }
    }

    private void Save() => _save?.Invoke(JsonSerializer.Serialize(new Memory(_search.Remember(), _fetch.Remember(), _pausedUntil, _why)));

    public async void Ask(TradeAsk ask)
    {
        var before = _queue.First;
        while (before != null && before.Value.Turn <= ask.Turn) before = before.Next;
        if (before != null) _queue.AddBefore(before, ask);
        else _queue.AddLast(ask);
        if (_running) return;
        _running = true;
        try
        {
            while (_queue.First?.Value is { } next)
            {
                if (!next.Wanted())
                {
                    _queue.Remove(next);
                    continue;
                }
                if (Quick(next) is { } ready)
                {
                    _queue.Remove(next);
                    Settle(next, ready);
                    continue;
                }
                var wait = _search.Wait() is var a && _fetch.Wait() is var b && a > b ? a : b;
                if (wait > TimeSpan.Zero)
                {
                    foreach (var waiting in _queue.Where(q => q.Wanted()).ToList()) waiting.Waiting(wait);
                    await delay(wait < TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1)); // short, so a newer request can go first
                    continue;
                }
                _queue.Remove(next);
                var result = await Run(next);
                if (result.Problem == null) _known[Key(next)] = (now(), result);
                if (next.Wanted()) Settle(next, result);
            }
        }
        finally { _running = false; }
    }

    /// <summary>Hands over what was found, or goes first in the queue again with the next search. That one waits for the limits like any other.</summary>
    private void Settle(TradeAsk ask, TradeResult result)
    {
        if (result.TooComplex && (ask.Plainer ?? ask.Wider.LastOrDefault()) is { } shorter)
        {
            _queue.AddFirst(new TradeAsk
            {
                Query = shorter, League = ask.League, Turn = ask.Turn, Wanted = ask.Wanted, Waiting = ask.Waiting, Done = ask.Done, IsPlainer = ask.Plainer != null,
            });
            return;
        }
        if (result.Problem != null && ask.Before is { Listings.Count: > 0 } had) result = had;
        else if (result.Problem == null)
        {
            string? next = result.Listings.Count < 3 && ask.Wider.Count > 0 ? ask.Wider[0] : result.Listings.Count == 0 ? ask.Plainer : null;
            if (next != null)
            {
                var wider = ask.Wider.Count > 0;
                _queue.AddFirst(new TradeAsk
                {
                    Query = next, League = ask.League, Turn = ask.Turn, Wanted = ask.Wanted, Waiting = ask.Waiting, Done = ask.Done, Before = result,
                    Wider = wider ? [.. ask.Wider.Skip(1)] : [], Plainer = wider ? ask.Plainer : null, IsPlainer = !wider,
                });
                return;
            }
        }
        ask.Done(result.Problem == null && ask.IsPlainer ? result with { Plainer = true } : result);
    }

    private static string Key(TradeAsk ask) => ask.League + "\n" + ask.Query;

    private TradeResult? Quick(TradeAsk ask)
    {
        foreach (var old in _known.Where(k => now() - k.Value.At > Keep).Select(k => k.Key).ToList()) _known.Remove(old);
        if (_known.TryGetValue(Key(ask), out var known)) return known.Result;
        return now() < _pausedUntil ? Problem($"{_why} Searches are off until {_pausedUntil.ToLocalTime():HH:mm}.") : null;
    }

    private static TradeResult Problem(string text) => new([], 0, null, text);

    private TradeResult Pause(TimeSpan time, string why)
    {
        (_pausedUntil, _why) = (now() + time, why);
        Save();
        return Problem($"{why} Searches are off until {_pausedUntil.ToLocalTime():HH:mm}.");
    }

    private async Task<TradeResult> Run(TradeAsk ask)
    {
        try
        {
            var (found, problem) = await Call(_search, $"{Home}search/poe2/{Uri.EscapeDataString(ask.League.Trim())}", ask.Query);
            if (found == null) return problem!;
            var id = (string?)found["id"];
            var ids = (found["result"] as JsonArray ?? []).Select(r => (string?)r).OfType<string>().Where(r => Regex.IsMatch(r, "^[0-9a-f]{20,100}$")).ToList();
            var total = (int?)found["total"] ?? ids.Count;
            if (ids.Count == 0 || id == null) return new TradeResult([], 0, id);
            (var items, problem) = await Call(_fetch, $"{Home}fetch/{string.Join(',', ids.Take(10))}?query={Uri.EscapeDataString(id)}", null);
            if (items == null) return problem!;
            return new TradeResult((items["result"] as JsonArray ?? []).Select(Read).OfType<Listing>().ToList(), total, id);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return Pause(TimeSpan.FromMinutes(1), "Couldn't reach the trade site."); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return Pause(TimeSpan.FromMinutes(5), "The trade site sent something StashTagger can't read."); }
    }

    private async Task<(JsonNode?, TradeResult?)> Call(RateBudget budget, string url, string? json)
    {
        budget.Sent();
        Save(); // before it goes out, so closing now can't lose it
        var reply = await site.Send(url, json);
        budget.Learn(reply.Header);
        Save();
        if (reply.Status == 200) return (JsonNode.Parse(reply.Body) ?? throw new JsonException(), null);
        if (reply.Status == 429)
        {
            var seconds = int.TryParse(reply.Header("Retry-After"), out var s) ? Math.Clamp(s, 60, 86400) : 1800;
            return (null, Pause(TimeSpan.FromSeconds(seconds + 5), "The trade site asked us to slow down."));
        }
        if (reply.Status is 401 or 403) return (null, Pause(TimeSpan.FromMinutes(30), "The trade site refused the search."));
        if (reply.Status is 400 or 404)
        {
            string? said = null;
            try { said = (string?)JsonNode.Parse(reply.Body)?["error"]?["message"]; }
            catch (JsonException) { }
            return (null, Problem("The trade site didn't accept this search" + (said == null ? ". Check the league name." : $": {said}"))
                with { TooComplex = said?.Contains("too complex", StringComparison.OrdinalIgnoreCase) == true });
        }
        return (null, Pause(TimeSpan.FromMinutes(5), $"The trade site has a problem ({reply.Status})."));
    }

    private static Listing? Read(JsonNode? entry)
    {
        if (entry?["listing"]?["price"] is not { } price || entry["item"] is not { } item) return null;
        if ((double?)price["amount"] is not { } amount || (string?)price["currency"] is not { } currency) return null;
        var mods = new[] { "implicitMods", "fracturedMods", "explicitMods", "desecratedMods", "craftedMods" }
            .SelectMany(k => item[k] as JsonArray ?? [])
            .Select(m => m is JsonObject o ? (string?)o["description"] : (string?)m).OfType<string>()
            .Select(m => Regex.Replace(m, @"\[(?:[^\]|]*\|)?([^\]]*)\]", "$1")).ToList();
        var name = (string?)item["name"] is { Length: > 0 } n ? n : (string?)item["typeLine"] ?? "";
        var listed = DateTimeOffset.TryParse((string?)entry["listing"]!["indexed"], CultureInfo.InvariantCulture, out var at) ? at : (DateTimeOffset?)null;
        return new Listing(amount, currency, name, mods, listed);
    }
}
