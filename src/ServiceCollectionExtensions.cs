using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Coin;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the tax calculator and rule table (the <see cref="TaxRuleTable.Starter"/> data unless you register your own <see cref="ITaxRuleTable"/> first)
    /// and, if an <see cref="IExchangeRateProvider"/> is registered, the currency converter. Coin ships no rate provider.
    /// </summary>
    public static IServiceCollection AddCoin(this IServiceCollection services, Action<TaxOptions>? configure = null)
    {
        var o = services.AddOptions<TaxOptions>();
        if (configure is not null) o.Configure(configure);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ITaxRuleTable>(_ => TaxRuleTable.Starter());
        services.TryAddSingleton<ITaxCalculator, TaxCalculator>();
        services.TryAddSingleton<ICurrencyConverter, CurrencyConverter>();
        return services;
    }
}
