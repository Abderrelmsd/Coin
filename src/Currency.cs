namespace Coin;

/// <summary>ISO 4217 currency metadata: the number of minor-unit digits (JPY 0, EUR 2, KWD 3…).</summary>
public sealed record CurrencyInfo(string Code, int MinorUnits)
{
    private static readonly Dictionary<string, int> Table = BuildTable();

    /// <summary>Known currency (throws for unknown codes so typos fail fast).</summary>
    public static CurrencyInfo Get(string code)
    {
        var c = Normalize(code);
        return Table.TryGetValue(c, out var digits) ? new CurrencyInfo(c, digits) : throw new UnknownCurrencyException(c);
    }

    public static bool IsKnown(string code) => code is { Length: 3 } && Table.ContainsKey(code.ToUpperInvariant());

    /// <summary>Registers (or overrides) a currency, e.g. a crypto asset or a new ISO code.</summary>
    public static void Register(string code, int minorUnits)
    {
        var c = Normalize(code);
        if (minorUnits is < 0 or > 18) throw new ArgumentOutOfRangeException(nameof(minorUnits));
        lock (Table) Table[c] = minorUnits;
    }

    internal static string Normalize(string code)
    {
        if (code is null || code.Length != 3 || !code.All(char.IsAsciiLetter)) throw new UnknownCurrencyException(code ?? "");
        return code.ToUpperInvariant();
    }

    private static Dictionary<string, int> BuildTable()
    {
        var t = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in "AED AFN ALL AMD ANG AOA ARS AUD AWG AZN BAM BBD BDT BGN BMD BND BOB BRL BSD BTN BWP BYN BZD CAD CDF CHF CNY COP CRC CUP CZK DKK DOP DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD GTQ GYD HKD HNL HTG HUF IDR ILS INR IRR ISK JMD KES KGS KHR KPW KRW KYD KZT LAK LBP LKR LRD LSL MAD MDL MGA MKD MMK MNT MOP MRU MUR MVR MWK MXN MYR MZN NAD NGN NIO NOK NPR NZD PAB PEN PGK PHP PKR PLN QAR RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE SOS SRD SSP STN SYP SZL THB TJS TMT TOP TRY TTD TWD TZS UAH UGX USD UYU UZS VES WST XAF XCD XOF XPF YER ZAR ZMW ZWL".Split(' ')) t[c] = 2;
        foreach (var c in "BIF CLP DJF GNF ISK JPY KMF KRW PYG RWF UGX UYI VND VUV XAF XOF XPF".Split(' ')) t[c] = 0;
        foreach (var c in "BHD IQD JOD KWD LYD OMR TND".Split(' ')) t[c] = 3;
        t["CLF"] = 4; t["UYW"] = 4;
        return t;
    }
}

public class CoinException(string message) : Exception(message);
public sealed class UnknownCurrencyException(string code) : CoinException($"'{code}' is not a known ISO 4217 currency code.");
public sealed class CurrencyMismatchException(string a, string b) : CoinException($"Cannot combine {a} with {b}: convert one currency to the other first.");
