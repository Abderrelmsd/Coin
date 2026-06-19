using System.Globalization;

namespace Coin;

/// <summary>
/// An amount of a currency: immutable, exact (<see cref="decimal"/>). Arithmetic between different currencies throws
/// <see cref="CurrencyMismatchException"/> — convert explicitly with <see cref="ICurrencyConverter"/>.
/// Amounts are never rounded implicitly; call <see cref="Round"/> where your rules say to (usually when presenting or persisting).
/// </summary>
public readonly record struct Money : IComparable<Money>, IFormattable
{
    public decimal Amount { get; }
    public string CurrencyCode { get; }

    public Money(decimal amount, string currencyCode)
    {
        Amount = amount;
        CurrencyCode = CurrencyInfo.Normalize(currencyCode);
    }

    public static Money Zero(string currencyCode) => new(0m, currencyCode);

    /// <summary>Amount from a whole number of minor units (cents): <c>FromMinor(1999, "USD")</c> = 19.99 USD.</summary>
    public static Money FromMinor(long minor, string currencyCode)
    {
        var info = CurrencyInfo.Get(currencyCode);
        return new Money(minor / Pow10(info.MinorUnits), info.Code);
    }

    /// <summary>Rounded to the currency's minor units, as a whole number of minor units.</summary>
    public long ToMinor(MidpointRounding mode = MidpointRounding.AwayFromZero)
    {
        var info = CurrencyInfo.Get(CurrencyCode);
        return decimal.ToInt64(Math.Round(Amount * Pow10(info.MinorUnits), 0, mode));
    }

    /// <summary>Rounds to the currency's minor units (default: half away from zero — the usual commercial rule).</summary>
    public Money Round(MidpointRounding mode = MidpointRounding.AwayFromZero)
        => new(Math.Round(Amount, CurrencyInfo.Get(CurrencyCode).MinorUnits, mode), CurrencyCode);

    public bool IsZero => Amount == 0m;
    public bool IsNegative => Amount < 0m;
    public Money Abs() => new(Math.Abs(Amount), CurrencyCode);

    // ---- arithmetic ----------------------------------------------------------------------------------------
    public static Money operator +(Money a, Money b) { Same(a, b); return new(a.Amount + b.Amount, a.CurrencyCode); }
    public static Money operator -(Money a, Money b) { Same(a, b); return new(a.Amount - b.Amount, a.CurrencyCode); }
    public static Money operator -(Money a) => new(-a.Amount, a.CurrencyCode);
    public static Money operator *(Money a, decimal f) => new(a.Amount * f, a.CurrencyCode);
    public static Money operator *(decimal f, Money a) => a * f;
    public static Money operator /(Money a, decimal d) => d == 0m ? throw new DivideByZeroException() : new(a.Amount / d, a.CurrencyCode);

    /// <summary>The ratio of two amounts of the same currency (e.g. share of a total).</summary>
    public static decimal operator /(Money a, Money b) { Same(a, b); return b.Amount == 0m ? throw new DivideByZeroException() : a.Amount / b.Amount; }

    public static bool operator <(Money a, Money b) => a.CompareTo(b) < 0;
    public static bool operator >(Money a, Money b) => a.CompareTo(b) > 0;
    public static bool operator <=(Money a, Money b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Money a, Money b) => a.CompareTo(b) >= 0;

    public int CompareTo(Money other) { Same(this, other); return Amount.CompareTo(other.Amount); }

    /// <summary>Same value and currency (1.0 EUR == 1.00 EUR).</summary>
    public bool Equals(Money other) => Amount == other.Amount && CurrencyCode == other.CurrencyCode;
    public override int GetHashCode() => HashCode.Combine(Amount, CurrencyCode); // decimal hashes equal for 1.0 and 1.00

    public static Money Sum(IEnumerable<Money> items, string currencyCode)
    {
        var total = Zero(currencyCode);
        foreach (var m in items) total += m;
        return total;
    }

    /// <summary>
    /// Splits the amount by <paramref name="ratios"/> into parts (in minor units) that add up to exactly the original — no cent is created or lost.
    /// Remainders go to the parts with the largest fractional share (ties: earlier part first).
    /// </summary>
    public IReadOnlyList<Money> Allocate(params int[] ratios)
    {
        if (ratios is null || ratios.Length == 0 || ratios.Any(r => r < 0) || ratios.Sum(r => (long)r) == 0) throw new ArgumentException("Ratios must be non-negative and not all zero.", nameof(ratios));
        var info = CurrencyInfo.Get(CurrencyCode);
        var scale = Pow10(info.MinorUnits);
        var totalMinor = Amount * scale;
        if (totalMinor != decimal.Truncate(totalMinor)) throw new CoinException("Round the amount to the currency's minor units before allocating.");

        var total = (long)totalMinor;
        var sum = ratios.Sum(r => (long)r);
        var sign = Math.Sign(total);
        var abs = Math.Abs(total);
        var parts = ratios.Select(r => abs * r / sum).ToArray();
        var remainder = abs - parts.Sum();
        foreach (var i in Enumerable.Range(0, ratios.Length).OrderByDescending(i => (abs * ratios[i]) % sum).ThenBy(i => i).Take((int)remainder))
            parts[i]++;
        var code = CurrencyCode;
        return [.. parts.Select(p => new Money(sign * p / scale, code))];
    }

    /// <summary>Splits into <paramref name="parts"/> equal-as-possible shares (see <see cref="Allocate"/>).</summary>
    public IReadOnlyList<Money> Split(int parts) => parts < 1 ? throw new ArgumentOutOfRangeException(nameof(parts)) : Allocate(Enumerable.Repeat(1, parts).ToArray());

    // ---- text ----------------------------------------------------------------------------------------------
    /// <summary>"12.34 EUR" (invariant, minor-unit digits). Use <see cref="Parse"/> to read it back.</summary>
    public override string ToString() => ToString(null, CultureInfo.InvariantCulture);

    public string ToString(string? format, IFormatProvider? provider)
    {
        var digits = CurrencyInfo.Get(CurrencyCode).MinorUnits;
        return string.Create(provider ?? CultureInfo.InvariantCulture, $"{Round().Amount.ToString("F" + digits, provider ?? CultureInfo.InvariantCulture)} {CurrencyCode}");
    }

    public static Money Parse(string text)
    {
        if (!TryParse(text, out var m)) throw new FormatException($"'{text}' is not in the form '12.34 EUR'.");
        return m;
    }

    public static bool TryParse(string? text, out Money money)
    {
        money = default;
        var parts = text?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts is not { Length: 2 } || !decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || !CurrencyInfo.IsKnown(parts[1])) return false;
        money = new Money(amount, parts[1]);
        return true;
    }

    private static void Same(Money a, Money b)
    {
        if (a.CurrencyCode != b.CurrencyCode) throw new CurrencyMismatchException(a.CurrencyCode ?? "?", b.CurrencyCode ?? "?");
    }

    private static decimal Pow10(int n) { var r = 1m; for (var i = 0; i < n; i++) r *= 10m; return r; }
}
