namespace Coin;

/// <summary>One tax that applies in a place (country, optionally region) to a category of goods, over a validity period.</summary>
/// <param name="Region">null = the whole country; otherwise a sub-national code (e.g. "CA-QC", "US-CA"). Region rules are added to (not replace) country rules unless <paramref name="Overrides"/>.</param>
/// <param name="Category">null = all goods; otherwise e.g. "reduced", "books", "food".</param>
/// <param name="Compound">The tax base includes the taxes applied before it (e.g. a tax on tax).</param>
/// <param name="Overrides">This rule replaces the wider-scope rule of the same name instead of stacking.</param>
public sealed record TaxRule(string Country, string Name, decimal Rate, string? Region = null, string? Category = null,
    DateOnly? EffectiveFrom = null, DateOnly? EffectiveTo = null, bool Compound = false, bool Overrides = false)
{
    public bool AppliesOn(DateOnly date) => (EffectiveFrom is null || date >= EffectiveFrom) && (EffectiveTo is null || date <= EffectiveTo);
}

public enum TaxTreatment
{
    /// <summary>Charge the rules' rates.</summary>
    Standard,
    /// <summary>Zero-rated by law for this supply (e.g. EU B2B cross-border reverse charge, exports): amount is net, tax is zero.</summary>
    ReverseCharge,
    /// <summary>Exempt supply.</summary>
    Exempt,
}

public sealed record TaxContext(string Country, string? Region = null, string? Category = null, DateOnly? Date = null, TaxTreatment Treatment = TaxTreatment.Standard);

public sealed record TaxLine(string Name, decimal Rate, Money Amount);

/// <param name="Net">Before tax.</param><param name="Tax">Total tax.</param><param name="Gross">Net + tax.</param>
public sealed record TaxResult(Money Net, Money Tax, Money Gross, IReadOnlyList<TaxLine> Lines, TaxTreatment Treatment);

/// <summary>A queryable table of tax rules — extend it with your own data (it is only a starting point).</summary>
public interface ITaxRuleTable
{
    /// <summary>Rules that apply to the place/category on the date, ordered as they should be applied (non-compound first, then compound).</summary>
    IReadOnlyList<TaxRule> Find(string country, string? region, string? category, DateOnly date);
}

public sealed class TaxRuleTable : ITaxRuleTable
{
    private readonly List<TaxRule> _rules;

    public TaxRuleTable(IEnumerable<TaxRule>? rules = null) => _rules = [.. rules ?? []];

    public static TaxRuleTable Empty => new();

    /// <summary>
    /// Standard VAT/GST rates of the EU-27, United Kingdom, Switzerland, Norway, Australia, New Zealand and Canada (federal GST) as known at authoring time.
    /// <b>Starter data — rates change; verify against official sources and adjust before relying on it.</b> Reduced rates are not included.
    /// </summary>
    public static TaxRuleTable Starter() => new(StarterRules);

    public TaxRuleTable Add(TaxRule rule) { lock (_rules) _rules.Add(rule); return this; }

    public IReadOnlyList<TaxRule> Find(string country, string? region, string? category, DateOnly date)
    {
        var c = country.ToUpperInvariant();
        IEnumerable<TaxRule> candidates;
        lock (_rules) candidates = [.. _rules];

        var matching = candidates.Where(r => r.Country.Equals(c, StringComparison.OrdinalIgnoreCase) && r.AppliesOn(date)
            && (r.Category is null || r.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            && (r.Region is null || r.Region.Equals(region, StringComparison.OrdinalIgnoreCase))).ToList();

        // A category-specific rule replaces the all-goods rule of the same name (e.g. reduced VAT instead of standard).
        matching = [.. matching.Where(r => r.Category is not null || !matching.Any(o => o.Category is not null && o.Name == r.Name))];
        // A region rule marked Overrides replaces the country-wide rule of the same name.
        matching = [.. matching.Where(r => r.Region is not null || !matching.Any(o => o.Region is not null && o.Overrides && o.Name == r.Name))];
        return [.. matching.OrderBy(r => r.Compound).ThenBy(r => r.Name, StringComparer.Ordinal)];
    }

    private static readonly TaxRule[] StarterRules = BuildStarter();

    private static TaxRule[] BuildStarter()
    {
        var vat = new Dictionary<string, decimal>
        {
            ["AT"] = .20m, ["BE"] = .21m, ["BG"] = .20m, ["HR"] = .25m, ["CY"] = .19m, ["CZ"] = .21m, ["DK"] = .25m, ["EE"] = .24m, ["FI"] = .255m, ["FR"] = .20m,
            ["DE"] = .19m, ["GR"] = .24m, ["HU"] = .27m, ["IE"] = .23m, ["IT"] = .22m, ["LV"] = .21m, ["LT"] = .21m, ["LU"] = .17m, ["MT"] = .18m, ["NL"] = .21m,
            ["PL"] = .23m, ["PT"] = .23m, ["RO"] = .21m, ["SK"] = .23m, ["SI"] = .22m, ["ES"] = .21m, ["SE"] = .25m, ["GB"] = .20m, ["NO"] = .25m, ["CH"] = .081m,
        };
        var rules = vat.Select(kv => new TaxRule(kv.Key, "VAT", kv.Value)).ToList();
        rules.Add(new TaxRule("AU", "GST", .10m)); rules.Add(new TaxRule("NZ", "GST", .15m)); rules.Add(new TaxRule("CA", "GST", .05m));
        return [.. rules];
    }
}

public interface ITaxCalculator
{
    /// <summary>Adds tax to a net amount.</summary>
    TaxResult AddTax(Money net, TaxContext context);

    /// <summary>Extracts the tax from a tax-inclusive amount (e.g. a consumer price), so net + tax = gross exactly.</summary>
    TaxResult ExtractTax(Money gross, TaxContext context);
}

public sealed class TaxOptions
{
    /// <summary>Rounding applied to each tax line (at the currency's minor units). Jurisdictions differ; half-away-from-zero is the common default.</summary>
    public MidpointRounding Rounding { get; set; } = MidpointRounding.AwayFromZero;

    /// <summary>Throw when no rule exists for the place (default) instead of silently charging no tax.</summary>
    public bool ThrowWhenNoRule { get; set; } = true;
}

public sealed class NoTaxRuleException(string country, string? region, string? category)
    : CoinException($"No tax rule for country '{country}'{(region is null ? "" : $", region '{region}'")}{(category is null ? "" : $", category '{category}'")}. Add a rule (or a zero-rate rule) to the tax table.");

internal sealed class TaxCalculator(ITaxRuleTable rules, Microsoft.Extensions.Options.IOptions<TaxOptions> options, TimeProvider time) : ITaxCalculator
{
    private readonly TaxOptions _o = options.Value;

    public TaxResult AddTax(Money net, TaxContext c)
    {
        var applicable = Rules(net, c, out var treatment);
        var lines = new List<TaxLine>();
        var running = net.Round(_o.Rounding);
        var baseNet = running;
        foreach (var r in applicable)
        {
            var taxBase = r.Compound ? running : baseNet;
            var amount = (taxBase * r.Rate).Round(_o.Rounding);
            lines.Add(new TaxLine(r.Name, r.Rate, amount));
            running += amount;
        }
        var tax = Money.Sum(lines.Select(l => l.Amount), net.CurrencyCode);
        return new TaxResult(baseNet, tax, baseNet + tax, lines, treatment);
    }

    public TaxResult ExtractTax(Money gross, TaxContext c)
    {
        var applicable = Rules(gross, c, out var treatment);
        var g = gross.Round(_o.Rounding);
        if (applicable.Count == 0) return new TaxResult(g, Money.Zero(g.CurrencyCode), g, [], treatment);

        // gross = net × (1 + Σ non-compound rates) × Π(1 + compound rates)… solved for net with stacked rates:
        // net·(1 + a) where a is the effective combined rate of the sequence.
        var factor = 1m + applicable.Where(r => !r.Compound).Sum(r => r.Rate);
        foreach (var r in applicable.Where(r => r.Compound)) factor *= 1m + r.Rate;
        var net = (g / factor).Round(_o.Rounding);

        var result = AddTax(net, c);
        // Rounding can leave the recomputed gross a minor unit off; the difference belongs to the tax (the net is the anchor), so gross is honoured exactly.
        var drift = g - result.Gross;
        if (drift.IsZero) return result;
        var lines = result.Lines.ToList();
        var last = lines.Count - 1;
        lines[last] = lines[last] with { Amount = lines[last].Amount + drift };
        var tax = Money.Sum(lines.Select(l => l.Amount), g.CurrencyCode);
        return new TaxResult(net, tax, net + tax, lines, treatment);
    }

    private IReadOnlyList<TaxRule> Rules(Money amount, TaxContext c, out TaxTreatment treatment)
    {
        treatment = c.Treatment;
        if (c.Treatment != TaxTreatment.Standard) return [];
        var date = c.Date ?? DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var found = rules.Find(c.Country, c.Region, c.Category, date);
        if (found.Count == 0 && _o.ThrowWhenNoRule) throw new NoTaxRuleException(c.Country, c.Region, c.Category);
        return found;
    }
}
