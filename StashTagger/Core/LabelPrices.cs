namespace StashTagger.Core;

/// <summary>Puts the cheapest listing like it in the corner of a label, when asked for or for every label of the kinds chosen in the options.</summary>
public static class LabelPrices
{
    private static string For(TimeSpan time) => time.TotalSeconds < 90 ? $"{Math.Ceiling(time.TotalSeconds):0} s" : $"{Math.Ceiling(time.TotalMinutes):0} min";

    public static void Start(Controller controller, TradeSearch search, Func<FilterSet> filters, TradeOptions options) => controller.Labelled += (tag, asked) =>
    {
        if (tag.Verdict is Verdict.Stash or Verdict.Value) return; // those have an exchange of their own
        if (!asked && !options.Wants(tag.Verdict)) return;
        var item = tag.Item;
        var stats = Trade.Stats(item, filters(), options);
        if (!Trade.Searchable(item, stats))
        {
            controller.SetPrice(item, item.Unidentified ? "unid" : "-"); // a search would find every item of the kind
            return;
        }
        if (tag.Price.Length == 0 || tag.Price == "?") controller.SetPrice(item, "...");
        var (first, wider, plainer) = Trade.Queries(item, stats, options);
        search.Ask(new TradeAsk
        {
            Query = first, Wider = wider, Plainer = plainer,
            League = options.League,
            Turn = asked || tag.Verdict is Verdict.Market or Verdict.Check ? 1 : 2,
            Wanted = () => controller.Shows(item),
            Waiting = time =>
            {
                if (controller.PriceOf(item) is "..." or "") controller.SetPrice(item, "wait");
                if (asked && time > TimeSpan.FromSeconds(2)) controller.Tell(item, $"Price checks are at their limit: the next one goes out in {For(time)}");
            },
            Done = result =>
            {
                var worth = options.Judge(result.Listings, result.Plainer);
                controller.SetPrice(item, result.Problem != null ? "?" : result.Listings.Count > 0 ? options.Shown(result.Listings, worth) + (result.Plainer ? "+" : "") : "none", worth);
            },
        });
    };
}
