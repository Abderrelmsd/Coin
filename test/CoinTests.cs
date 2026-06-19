using Microsoft.Extensions.DependencyInjection;

namespace Coin.Tests;

public class MoneyTests
{
    private static Money Eur(decimal a) => new(a, "EUR");
    private static Money Usd(decimal a) => new(a, "USD");

    [Fact]
    public void Arithmetic_is_exact_and_stays_in_the_same_currency()
    {
        Assert.Equal(Eur(0.30m), Eur(0.1m) + Eur(0.2m));           // no binary-float drift
        Assert.Equal(Eur(1.5m), Eur(4m) - Eur(2.5m));
        Assert.Equal(Eur(-3m), -Eur(3m));
        Assert.Equal(Eur(7.5m), Eur(2.5m) * 3m);
        Assert.Equal(Eur(7.5m), 3m * Eur(2.5m));
        Assert.Equal(Eur(2.5m), Eur(10m) / 4m);
        Assert.Equal(0.25m, Eur(1m) / Eur(4m));
        Assert.Equal("EUR", (Eur(1) + Eur(2)).CurrencyCode);
    }

    [Fact]
    public void Mixing_currencies_throws_everywhere_it_could_silently_corrupt_data()
    {
        Assert.Throws<CurrencyMismatchException>(() => Eur(1) + Usd(1));
        Assert.Throws<CurrencyMismatchException>(() => Eur(1) - Usd(1));
        Assert.Throws<CurrencyMismatchException>(() => Eur(1) < Usd(1));
        Assert.Throws<CurrencyMismatchException>(() => Eur(1).CompareTo(Usd(1)));
        Assert.Throws<CurrencyMismatchException>(() => Eur(1) / Usd(1));
        Assert.Throws<CurrencyMismatchException>(() => Money.Sum([Eur(1), Usd(1)], "EUR"));
        Assert.False(Eur(1).Equals(Usd(1)));      // equality just says "different", it never throws
        Assert.NotEqual(Eur(1), Usd(1));
        Assert.Throws<DivideByZeroException>(() => Eur(1) / 0m);
        Assert.Throws<DivideByZeroException>(() => Eur(1) / Eur(0));
    }

    [Fact]
    public void Equality_ignores_decimal_scale_and_hash_codes_agree()
    {
        Assert.Equal(new Money(1.0m, "eur"), new Money(1.00m, "EUR"));
        Assert.Equal(new Money(1.0m, "EUR").GetHashCode(), new Money(1.000m, "EUR").GetHashCode());
        Assert.True(Eur(1) < Eur(2) && Eur(2) >= Eur(2) && Eur(3) > Eur(2) && Eur(2) <= Eur(2));
        Assert.Equal([Eur(1), Eur(2), Eur(3)], new[] { Eur(3), Eur(1), Eur(2) }.Order());
    }

    [Theory]
    [InlineData("EUR")] [InlineData("eur")]
    public void Currency_codes_are_normalized(string code) => Assert.Equal("EUR", new Money(1, code).CurrencyCode);

    [Theory]
    [InlineData("")] [InlineData("EU")] [InlineData("EURO")] [InlineData("E1R")] [InlineData("XXX1")]
    public void Malformed_currency_codes_are_rejected(string code) => Assert.Throws<UnknownCurrencyException>(() => new Money(1, code));

    [Fact]
    public void Default_struct_is_not_usable_money()
    {
        var d = default(Money);
        Assert.Null(d.CurrencyCode);          // a default(Money) has no currency: arithmetic with it fails loudly
        Assert.Throws<CurrencyMismatchException>(() => d + Eur(1));
    }

    [Theory]
    [InlineData("USD", 1999, "19.99")]
    [InlineData("JPY", 1500, "1500")]
    [InlineData("KWD", 1234, "1.234")]
    [InlineData("EUR", -5, "-0.05")]
    public void Minor_units_follow_the_currency(string code, long minor, string expected)
    {
        var m = Money.FromMinor(minor, code);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), m.Amount);
        Assert.Equal(minor, m.ToMinor());
    }

    [Fact]
    public void Rounding_uses_the_currencys_digits_and_a_selectable_midpoint_rule()
    {
        Assert.Equal(Eur(1.01m), Eur(1.005m).Round());                               // away from zero (commercial)
        Assert.Equal(Eur(1.00m), Eur(1.005m).Round(MidpointRounding.ToEven));        // banker's
        Assert.Equal(Eur(-1.01m), Eur(-1.005m).Round());
        Assert.Equal(new Money(1235m, "JPY"), new Money(1234.5m, "JPY").Round());
        Assert.Equal(new Money(1.235m, "KWD"), new Money(1.2345m, "KWD").Round());
        Assert.Equal(1235, new Money(1234.5m, "JPY").ToMinor());
    }

    [Fact]
    public void Allocate_never_creates_or_loses_a_minor_unit()
    {
        Assert.Equal([Usd(33.34m), Usd(33.33m), Usd(33.33m)], Usd(100).Allocate(1, 1, 1));
        Assert.Equal([Usd(0.03m), Usd(0.02m)], Usd(0.05m).Allocate(3, 2));
        Assert.Equal([Usd(0.01m), Usd(0.00m), Usd(0.00m)], Usd(0.01m).Allocate(1, 1, 1));
        Assert.Equal([Usd(70m), Usd(0m), Usd(30m)], Usd(100).Allocate(7, 0, 3));
        Assert.Equal([Usd(-33.34m), Usd(-33.33m), Usd(-33.33m)], Usd(-100).Allocate(1, 1, 1));
        Assert.Equal([new Money(334, "JPY"), new Money(333, "JPY"), new Money(333, "JPY")], new Money(1000, "JPY").Allocate(1, 1, 1));

        var rnd = new Random(1234);
        for (var i = 0; i < 500; i++)
        {
            var total = Money.FromMinor(rnd.Next(-100000, 100000), "EUR");
            var ratios = Enumerable.Range(0, rnd.Next(1, 8)).Select(_ => rnd.Next(0, 20)).ToArray();
            if (ratios.All(r => r == 0)) ratios[0] = 1;
            var parts = total.Allocate(ratios);
            Assert.Equal(total, Money.Sum(parts, "EUR"));                             // exact conservation
            Assert.All(parts.Zip(ratios), p => { if (p.Second == 0) Assert.True(p.First.IsZero); });   // zero ratio ⇒ nothing
        }
    }

    [Fact]
    public void Allocate_and_Split_validate_inputs()
    {
        Assert.Throws<ArgumentException>(() => Usd(1).Allocate());
        Assert.Throws<ArgumentException>(() => Usd(1).Allocate(0, 0));
        Assert.Throws<ArgumentException>(() => Usd(1).Allocate(1, -1));
        Assert.Throws<CoinException>(() => Usd(1.005m).Allocate(1, 1));               // must be rounded first
        Assert.Equal([Usd(5m), Usd(5m)], Usd(10).Split(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => Usd(1).Split(0));
    }

    [Fact]
    public void Text_form_roundtrips_and_uses_currency_digits()
    {
        Assert.Equal("12.34 EUR", Eur(12.34m).ToString());
        Assert.Equal("12.30 EUR", Eur(12.3m).ToString());
        Assert.Equal("1000 JPY", new Money(1000, "JPY").ToString());
        Assert.Equal("1.234 KWD", new Money(1.234m, "KWD").ToString());
        Assert.Equal(Eur(12.34m), Money.Parse("12.34 EUR"));
        Assert.Equal(Eur(-5m), Money.Parse("  -5   eur "));
        Assert.False(Money.TryParse("12.34", out _));
        Assert.False(Money.TryParse("abc EUR", out _));
        Assert.False(Money.TryParse("12.34 ZZZ", out _));
        Assert.False(Money.TryParse(null, out _));
        Assert.Throws<FormatException>(() => Money.Parse("nope"));
    }

    [Fact]
    public void Currency_table_covers_common_codes_and_is_extensible()
    {
        Assert.Equal(2, CurrencyInfo.Get("usd").MinorUnits);
        Assert.Equal(0, CurrencyInfo.Get("JPY").MinorUnits);
        Assert.Equal(3, CurrencyInfo.Get("BHD").MinorUnits);
        Assert.Throws<UnknownCurrencyException>(() => CurrencyInfo.Get("QQQ"));
        CurrencyInfo.Register("BTC", 8);
        Assert.Equal(8, new Money(0.00000001m, "BTC").Round().Amount == 0.00000001m ? 8 : 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => CurrencyInfo.Register("BTC", 30));
    }
}

public class ConversionTests
{
    private sealed class Rates : IExchangeRateProvider
    {
        public Dictionary<(string, string), decimal> Table { get; } = [];
        public List<(string From, string To, DateTimeOffset? AsOf)> Calls { get; } = [];
        public Task<ExchangeRate> GetRateAsync(string from, string to, DateTimeOffset? asOf = null, CancellationToken ct = default)
        {
            Calls.Add((from, to, asOf));
            return Table.TryGetValue((from, to), out var r) ? Task.FromResult(new ExchangeRate(from, to, r, asOf ?? DateTimeOffset.UnixEpoch)) : throw new RateNotFoundException(from, to, asOf);
        }
    }

    private static (ICurrencyConverter Converter, Rates Rates) Make()
    {
        var rates = new Rates();
        var s = new ServiceCollection().AddSingleton<IExchangeRateProvider>(rates).AddCoin().BuildServiceProvider();
        return (s.GetRequiredService<ICurrencyConverter>(), rates);
    }

    [Fact]
    public async Task Converts_with_the_direct_rate_and_rounds_to_the_target_currency()
    {
        var (c, rates) = Make();
        rates.Table[("USD", "EUR")] = 0.9234m;
        Assert.Equal(new Money(92.34m, "EUR"), await c.ConvertAsync(new Money(100, "USD"), "EUR"));
        Assert.Equal(new Money(92.34m, "EUR"), await c.ConvertAsync(new Money(100, "usd"), "eur"));
        Assert.Equal(new Money(0.92340m, "EUR"), await c.ConvertExactAsync(new Money(1, "USD"), "EUR"));   // exact = unrounded

        rates.Table[("USD", "JPY")] = 151.4567m;
        Assert.Equal(new Money(1515m, "JPY"), await c.ConvertAsync(new Money(10, "USD"), "JPY"));          // JPY has no minor units
    }

    [Fact]
    public async Task Falls_back_to_the_inverse_pair_and_passes_the_as_of_date_through()
    {
        var (c, rates) = Make();
        rates.Table[("EUR", "USD")] = 1.25m;
        var asOf = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(new Money(80m, "EUR"), await c.ConvertAsync(new Money(100, "USD"), "EUR", asOf));       // 100 / 1.25
        Assert.All(rates.Calls, call => Assert.Equal(asOf, call.AsOf));
        Assert.Equal([("USD", "EUR"), ("EUR", "USD")], rates.Calls.Select(x => (x.From, x.To)));
        await Assert.ThrowsAsync<RateNotFoundException>(() => c.ConvertAsync(new Money(1, "USD"), "GBP"));
    }

    [Fact]
    public async Task Same_currency_needs_no_rate()
    {
        var (c, rates) = Make();
        Assert.Equal(new Money(5.678m, "EUR"), await c.ConvertExactAsync(new Money(5.678m, "EUR"), "EUR"));
        Assert.Empty(rates.Calls);
        await Assert.ThrowsAsync<UnknownCurrencyException>(() => c.ConvertAsync(new Money(1, "EUR"), "??"));
    }

    [Fact]
    public async Task Bad_provider_answers_are_rejected()
    {
        var (c, rates) = Make();
        rates.Table[("USD", "EUR")] = 0m;
        await Assert.ThrowsAsync<CoinException>(() => c.ConvertAsync(new Money(1, "USD"), "EUR"));

        var wrongPair = new ServiceCollection().AddSingleton<IExchangeRateProvider>(new WrongPair()).AddCoin().BuildServiceProvider().GetRequiredService<ICurrencyConverter>();
        await Assert.ThrowsAsync<CoinException>(() => wrongPair.ConvertAsync(new Money(1, "USD"), "EUR"));
    }

    private sealed class WrongPair : IExchangeRateProvider
    {
        public Task<ExchangeRate> GetRateAsync(string from, string to, DateTimeOffset? asOf = null, CancellationToken ct = default) => Task.FromResult(new ExchangeRate("GBP", "EUR", 1.1m, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void No_rate_provider_is_registered_by_default()
    {
        var sp = new ServiceCollection().AddCoin().BuildServiceProvider();
        Assert.Null(sp.GetService<IExchangeRateProvider>());
    }
}

public class TaxTests
{
    private static ITaxCalculator Calc(ITaxRuleTable? table = null, Action<TaxOptions>? cfg = null)
    {
        var s = new ServiceCollection();
        if (table is not null) s.AddSingleton(table);
        s.AddCoin(cfg);
        return s.BuildServiceProvider().GetRequiredService<ITaxCalculator>();
    }

    private static Money Eur(decimal a) => new(a, "EUR");
    private static readonly DateOnly Today = new(2026, 1, 15);

    [Fact]
    public void Adds_country_vat_from_the_starter_table()
    {
        var r = Calc().AddTax(Eur(100), new TaxContext("DE", Date: Today));
        Assert.Equal((Eur(100), Eur(19), Eur(119)), (r.Net, r.Tax, r.Gross));
        Assert.Equal([new TaxLine("VAT", 0.19m, Eur(19))], r.Lines);
        Assert.Equal(Eur(20), Calc().AddTax(Eur(100), new TaxContext("fr", Date: Today)).Tax);
        Assert.Equal(new Money(25.5m, "EUR"), Calc().AddTax(Eur(100), new TaxContext("FI", Date: Today)).Tax);
    }

    [Fact]
    public void Extracts_tax_from_a_gross_price_and_always_honours_the_gross_exactly()
    {
        var calc = Calc();
        var r = calc.ExtractTax(Eur(119), new TaxContext("DE", Date: Today));
        Assert.Equal((Eur(100), Eur(19)), (r.Net, r.Tax));

        var rnd = new Random(7);
        foreach (var country in new[] { "DE", "FR", "GB", "FI", "CH", "NL" })
            for (var i = 0; i < 300; i++)
            {
                var gross = Money.FromMinor(rnd.Next(1, 5_000_000), "EUR");
                var x = calc.ExtractTax(gross, new TaxContext(country, Date: Today));
                Assert.Equal(gross, x.Gross);                       // consumers pay exactly the sticker price
                Assert.Equal(x.Net + x.Tax, x.Gross);               // and the invoice adds up
                Assert.Equal(x.Tax, Money.Sum(x.Lines.Select(l => l.Amount), "EUR"));
                Assert.False(x.Tax.IsNegative);
            }
    }

    [Fact]
    public void Tax_lines_are_rounded_to_minor_units_with_a_selectable_rule()
    {
        Assert.Equal(Eur(2.00m), Calc().AddTax(Eur(10.01m), new TaxContext("FR", Date: Today)).Tax);              // 2.002
        Assert.Equal(Eur(2.10m), Calc().AddTax(Eur(10.5m), new TaxContext("FR", Date: Today)).Tax);               // 2.10
        var table = new TaxRuleTable([new TaxRule("XX", "TAX", 0.5m)]);
        Assert.Equal(Eur(0.03m), Calc(table).AddTax(Eur(0.05m), new TaxContext("XX", Date: Today)).Tax);        // 0.025 → away from zero
        Assert.Equal(Eur(0.02m), Calc(table, o => o.Rounding = MidpointRounding.ToEven).AddTax(Eur(0.05m), new TaxContext("XX", Date: Today)).Tax); // banker's
        Assert.Equal(new Money(100m, "JPY"), Calc(new TaxRuleTable([new TaxRule("JP", "CT", 0.10m)])).AddTax(new Money(1000, "JPY"), new TaxContext("JP", Date: Today)).Tax);
    }

    [Fact]
    public void Rules_are_effective_dated()
    {
        var table = new TaxRuleTable([
            new TaxRule("FI", "VAT", 0.24m, EffectiveTo: new DateOnly(2024, 8, 31)),
            new TaxRule("FI", "VAT", 0.255m, EffectiveFrom: new DateOnly(2024, 9, 1)),
        ]);
        Assert.Equal(Eur(24), Calc(table).AddTax(Eur(100), new TaxContext("FI", Date: new DateOnly(2024, 8, 31))).Tax);
        Assert.Equal(Eur(25.5m), Calc(table).AddTax(Eur(100), new TaxContext("FI", Date: new DateOnly(2024, 9, 1))).Tax);
    }

    [Fact]
    public void Categories_and_regions_extend_or_override_country_rules()
    {
        var table = new TaxRuleTable([
            new TaxRule("DE", "VAT", 0.19m),
            new TaxRule("DE", "VAT", 0.07m, Category: "food"),                                   // replaces the standard rate for food
            new TaxRule("CA", "GST", 0.05m),
            new TaxRule("CA", "PST", 0.07m, Region: "CA-BC"),                                    // adds to GST in British Columbia
            new TaxRule("ES", "VAT", 0.21m),
            new TaxRule("ES", "VAT", 0.00m, Region: "ES-CN", Overrides: true),                   // regional rule replaces the country one
        ]);
        var calc = Calc(table);

        Assert.Equal(Eur(7), calc.AddTax(Eur(100), new TaxContext("DE", Category: "food", Date: Today)).Tax);
        Assert.Equal(Eur(19), calc.AddTax(Eur(100), new TaxContext("DE", Category: "books", Date: Today)).Tax);   // unknown category ⇒ standard

        var bc = calc.AddTax(new Money(100, "CAD"), new TaxContext("CA", "CA-BC", Date: Today));
        Assert.Equal(new Money(12, "CAD"), bc.Tax);
        Assert.Equal(["GST", "PST"], bc.Lines.Select(l => l.Name));
        Assert.Equal(new Money(5, "CAD"), calc.AddTax(new Money(100, "CAD"), new TaxContext("CA", "CA-ON", Date: Today)).Tax);   // other regions: GST only
        Assert.Equal(new Money(5, "CAD"), calc.AddTax(new Money(100, "CAD"), new TaxContext("CA", null, Date: Today)).Tax);

        Assert.Equal(Eur(21), calc.AddTax(Eur(100), new TaxContext("ES", Date: Today)).Tax);
        Assert.Equal(Eur(0), calc.AddTax(Eur(100), new TaxContext("ES", "ES-CN", Date: Today)).Tax);
    }

    [Fact]
    public void Compound_taxes_apply_to_the_base_plus_earlier_taxes()
    {
        var table = new TaxRuleTable([new TaxRule("ZZ", "A", 0.10m), new TaxRule("ZZ", "B", 0.10m, Compound: true)]);
        var calc = Calc(table);
        var r = calc.AddTax(Eur(100), new TaxContext("ZZ", Date: Today));
        Assert.Equal([new TaxLine("A", 0.10m, Eur(10)), new TaxLine("B", 0.10m, Eur(11))], r.Lines);                // B on 110
        Assert.Equal(Eur(121), r.Gross);
        var x = calc.ExtractTax(Eur(121), new TaxContext("ZZ", Date: Today));
        Assert.Equal((Eur(100), Eur(21)), (x.Net, x.Tax));
    }

    [Fact]
    public void Reverse_charge_and_exempt_supplies_carry_no_tax_even_without_rules()
    {
        var calc = Calc(TaxRuleTable.Empty);
        foreach (var treatment in new[] { TaxTreatment.ReverseCharge, TaxTreatment.Exempt })
        {
            var r = calc.AddTax(Eur(100), new TaxContext("FR", Treatment: treatment));
            Assert.Equal((Eur(100), Eur(0), Eur(100), treatment), (r.Net, r.Tax, r.Gross, r.Treatment));
            Assert.Empty(r.Lines);
            Assert.Equal(Eur(100), calc.ExtractTax(Eur(100), new TaxContext("FR", Treatment: treatment)).Net);
        }
    }

    [Fact]
    public void Missing_rules_fail_loudly_by_default_rather_than_charging_nothing()
    {
        Assert.Throws<NoTaxRuleException>(() => Calc().AddTax(Eur(100), new TaxContext("US", "US-CA", Date: Today)));
        Assert.Throws<NoTaxRuleException>(() => Calc(TaxRuleTable.Empty).ExtractTax(Eur(100), new TaxContext("DE", Date: Today)));
        Assert.Equal(Eur(0), Calc(cfg: o => o.ThrowWhenNoRule = false).AddTax(Eur(100), new TaxContext("US", Date: Today)).Tax);
    }

    [Fact]
    public void Starter_table_is_a_replaceable_starting_point_that_covers_the_eu()
    {
        var table = TaxRuleTable.Starter();
        var eu = "AT BE BG HR CY CZ DK EE FI FR DE GR HU IE IT LV LT LU MT NL PL PT RO SK SI ES SE".Split(' ');
        Assert.All(eu, c => Assert.Single(table.Find(c, null, null, Today)));
        table.Add(new TaxRule("US", "SalesTax", 0.0725m, Region: "US-CA"));
        Assert.Single(table.Find("US", "US-CA", null, Today));
        Assert.Empty(table.Find("US", "US-NY", null, Today));
    }
}
