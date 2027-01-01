namespace StashTagger.Core;

/// <summary>Puts the cheapest listing like it in the corner of each label as it is made.</summary>
public static class LabelPrices
{
    public static void Start(Controller controller, TradeSearch search, Func<FilterSet> filters, TradeOptions options) => controller.Labelled += tag =>
    {
        if (!options.Wants(tag.Verdict)) return;
        var item = tag.Item;
        var stats = Trade.Stats(item, filters(), options);
        if (!Trade.Searchable(item, stats))
        {
            controller.SetPrice(item, item.Unidentified ? "unid" : "-"); // a search would find every item of the kind
            return;
        }
        controller.SetPrice(item, "...");
        search.Ask(new TradeAsk
        {
            Query = Trade.Query(item, stats, options),
            League = options.League,
            Turn = tag.Verdict is Verdict.Market or Verdict.Check ? 1 : 2,
            Wanted = () => controller.Shows(item),
            Waiting = _ => controller.SetPrice(item, "wait"),
            Done = result =>
            {
                var worth = options.Judge(result.Listings);
                controller.SetPrice(item, result.Problem != null ? "?" : result.Listings.Count > 0 ? Shown(result.Listings, worth) : "none", worth);
            },
        });
    };

    /// <summary>The cheapest. Where that is too low but the usual price isn't, both, or the label would seem to contradict it.</summary>
    private static string Shown(IReadOnlyList<Listing> listings, Worth? worth) =>
        worth == Worth.Check ? $"{listings[0].Price} ~{listings[listings.Count / 2].Price}" : listings[0].Price;
}
