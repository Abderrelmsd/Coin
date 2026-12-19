# Coin

Money, currency conversion and tax, as exact, immutable values. Coin uses `decimal` arithmetic throughout, so there is no floating-point drift, and it refuses to silently mix currencies.

Use it wherever code touches prices, totals, invoices or taxes.

## Install

```bash
dotnet add package abderrelmsd.Coin
```

## Quick start

```csharp
var price = new Money(19.99m, "EUR");
var total = price * 3 + Money.FromMinor(500, "EUR");             // exact decimal arithmetic
var shares = total.Round().Split(3);                             // three parts that add up to exactly the total
// price + new Money(1, "USD")  ->  CurrencyMismatchException: convert explicitly

services.AddSingleton<IExchangeRateProvider, MyRates>();         // Coin ships NO rate provider; rates are your data
services.AddCoin();
var usd = await converter.ConvertAsync(price, "USD", asOf: invoiceDate);   // rounded to USD's minor units

var tax = taxCalculator.AddTax(net, new TaxContext("DE", Category: "food", Date: date));   // or ExtractTax(gross, ctx)
// tax.Net / tax.Tax / tax.Gross / tax.Lines
```

## Money

`Money` is an immutable value: a `decimal Amount` plus a validated ISO 4217 currency code.

- Arithmetic: `+ - * /` and comparisons. **Mixing currencies throws**; only `Equals` compares safely (different currencies are simply not equal). There is no implicit conversion.
- `Round()` uses the currency's decimal places (JPY 0, EUR 2, KWD 3) and a selectable midpoint rule (default: half away from zero). Coin never rounds implicitly. Amounts keep full precision until you round, and tax lines and conversions round where the rule is named.
- `Allocate` and `Split` divide an amount so **no cent is lost or created** (largest-remainder allocation, including negatives). They refuse unrounded input.
- `ToString` and `Parse` use forms like `"12.34 EUR"`. `Money.FromMinor(500, "EUR")` builds from minor units.
- `default(Money)` has no currency and fails loudly in arithmetic rather than acting like "0 of something".
- The ISO 4217 table is in code (`CurrencyInfo`) and can be extended with `Register`, so Money needs no external data.

## Conversion

`IExchangeRateProvider` has **no shipped implementation**. Where exchange rates come from, how they are cached, and how they are audited differ per product. The converter handles same-currency conversions without calling the provider, falls back to the inverse pair when only the opposite direction is published, validates what the provider returns (right pair, positive rate), and rounds the result to the target currency's minor units.

## Tax

The tax model is a rule table plus a calculator.

- A `TaxRule` has a country, name, rate, optional region and category, a validity period, whether it is compound, and whether it overrides others.
- Category rules replace all-goods rules of the same name. Region rules stack unless marked to override. Compound rules tax the running total.
- `AddTax(net, ...)` and `ExtractTax(gross, ...)`. When extracting, Coin solves the net from the gross with the stacked rates and then puts any rounding drift into the last tax line, so **the gross you give is always honoured exactly**.
- Reverse-charge and exempt supplies are explicit `TaxTreatment`s.
- A missing rule **throws** by default (`ThrowWhenNoRule`), because silently charging no tax is worse than an error.

**The starter tax table is sample data.** It contains standard rates for the EU-27, GB, CH, NO, AU, NZ and CA, with effective dating, for convenience. It is not authoritative: verify and extend it before relying on it.

## Configuration

| Option | Default | Meaning |
|---|---|---|
| `Rounding` | `AwayFromZero` | Midpoint rule for conversion and tax rounding |
| `ThrowWhenNoRule` | `true` | Throw when no tax rule applies |

## Depends on

Nothing else from this set of packages.
