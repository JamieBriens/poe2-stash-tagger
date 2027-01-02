namespace StashTagger.Core;

/// <summary>Puts the cheapest listing like it in the corner of a label, when asked for or for every label of the kinds chosen in the options.</summary>
public static class LabelPrices
{
    public static void Start(Controller controller, TradeSearch search, Func<FilterSet> filters, TradeOptions options) => controller.Labelled += (tag, asked) =>
    {
        if (tag.Verdict == Verdict.Stash) return; // currency has its own exchange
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
            Waiting = _ => { if (controller.PriceOf(item) is "..." or "") controller.SetPrice(item, "wait"); },
            Done = result =>
            {
                var worth = options.Judge(result.Listings, result.Plainer);
                controller.SetPrice(item, result.Problem != null ? "?" : result.Listings.Count > 0 ? Shown(result.Listings, worth) + (result.Plainer ? "+" : "") : "none", worth);
            },
        });
    };

    /// <summary>The cheapest. Where that is too low but the usual price isn't, both, or the label would seem to contradict it.</summary>
    private static string Shown(IReadOnlyList<Listing> listings, Worth? worth) =>
        worth == Worth.Check ? $"{listings[0].Price} ~{listings[listings.Count / 2].Price}" : listings[0].Price;
}
