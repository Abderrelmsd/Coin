namespace Coin;

/// <summary><paramref name="Rate"/> units of <paramref name="To"/> per one unit of <paramref name="From"/>.</summary>
public sealed record ExchangeRate(string From, string To, decimal Rate, DateTimeOffset AsOf)
{
    public ExchangeRate Invert() => new(To, From, 1m / Rate, AsOf);
}

public sealed class RateNotFoundException(string from, string to, DateTimeOffset? asOf)
    : CoinException($"No exchange rate {from}→{to}{(asOf is null ? "" : $" as of {asOf:O}")} is available.");

/// <summary>
/// Supplies exchange rates. Coin ships <b>no</b> implementation: rates are a data problem (ECB, an FX vendor, your own treasury table)
/// and each product wires the source and the caching/staleness policy it needs.
/// </summary>
public interface IExchangeRateProvider
{
    /// <exception cref="RateNotFoundException">No rate for the pair/date. (Coin then tries the inverse pair.)</exception>
    Task<ExchangeRate> GetRateAsync(string from, string to, DateTimeOffset? asOf = null, CancellationToken cancellationToken = default);
}

public interface ICurrencyConverter
{
    /// <summary>Converts and rounds to the target currency's minor units. Same-currency conversions return the amount unchanged (no provider call).</summary>
    Task<Money> ConvertAsync(Money amount, string toCurrency, DateTimeOffset? asOf = null, MidpointRounding rounding = MidpointRounding.AwayFromZero, CancellationToken cancellationToken = default);

    /// <summary>Converts without rounding (for intermediate calculations).</summary>
    Task<Money> ConvertExactAsync(Money amount, string toCurrency, DateTimeOffset? asOf = null, CancellationToken cancellationToken = default);
}

internal sealed class CurrencyConverter(IExchangeRateProvider provider) : ICurrencyConverter
{
    public async Task<Money> ConvertAsync(Money amount, string toCurrency, DateTimeOffset? asOf = null, MidpointRounding rounding = MidpointRounding.AwayFromZero, CancellationToken ct = default)
        => (await ConvertExactAsync(amount, toCurrency, asOf, ct)).Round(rounding);

    public async Task<Money> ConvertExactAsync(Money amount, string toCurrency, DateTimeOffset? asOf = null, CancellationToken ct = default)
    {
        var to = CurrencyInfo.Normalize(toCurrency);
        if (amount.CurrencyCode == to) return amount;

        ExchangeRate rate;
        try { rate = await provider.GetRateAsync(amount.CurrencyCode, to, asOf, ct); }
        catch (RateNotFoundException)
        {
            rate = (await provider.GetRateAsync(to, amount.CurrencyCode, asOf, ct)).Invert(); // only the opposite direction is published
        }
        if (rate.Rate <= 0m) throw new CoinException($"Exchange rate {rate.From}→{rate.To} must be positive.");
        if (rate.From != amount.CurrencyCode || rate.To != to) throw new CoinException($"The rate provider returned {rate.From}→{rate.To} for a {amount.CurrencyCode}→{to} request.");
        return new Money(amount.Amount * rate.Rate, to);
    }
}
