namespace ClaimsWorkbench.Domain;

public sealed record MarketInfo(string Code, string Name, string Currency, decimal FxToUsd, string TimeZone);

public static class MarketCatalog
{
    public static readonly IReadOnlyList<MarketInfo> All =
    [
        new("UK", "United Kingdom", "GBP", 1.27m, "Europe/London"),
        new("US", "United States", "USD", 1.00m, "America/New_York"),
        new("DE", "Germany", "EUR", 1.09m, "Europe/Berlin"),
        new("FR", "France", "EUR", 1.09m, "Europe/Paris"),
        new("SG", "Singapore", "SGD", 0.74m, "Asia/Singapore"),
        new("AU", "Australia", "AUD", 0.66m, "Australia/Sydney")
    ];

    private static readonly Dictionary<string, MarketInfo> ByCode =
        All.ToDictionary(m => m.Code, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, decimal> CurrencyFx = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = 1.00m,
        ["GBP"] = 1.27m,
        ["EUR"] = 1.09m,
        ["SGD"] = 0.74m,
        ["AUD"] = 0.66m
    };

    public static MarketInfo? Find(string code) => ByCode.GetValueOrDefault(code);

    public static decimal GetFxToUsd(string currency) =>
        CurrencyFx.TryGetValue(currency, out var fx) ? fx : 1.00m;

    public static long ToUsdMinor(long amountMinor, string currency)
    {
        var fx = GetFxToUsd(currency);
        return (long)Math.Round(amountMinor * fx, 0, MidpointRounding.AwayFromZero);
    }
}
