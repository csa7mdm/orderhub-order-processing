namespace OrderHub.Orders.Pricing;

public interface IPricingService
{
    /// <summary>Prices a single unit: tier discount first, then embroidery surcharge.</summary>
    decimal PriceUnit(decimal basePrice, SchoolTier tier, string? embroidery);
}

/// <summary>
/// The tier-discount and embroidery rules extracted from the legacy if/else
/// chain. This is the money calculation — it is deliberately pure (no I/O)
/// so every rule can be pinned by fast unit tests before migration cutover.
///
/// Rule order is preserved from the legacy code: the embroidery surcharge is
/// added AFTER the tier discount is applied, i.e. embroidery is never
/// discounted. That ordering is a real business rule, not an accident —
/// flipping it changes what Gold-tier parents pay.
/// </summary>
public sealed class PricingService : IPricingService
{
    internal const decimal GoldMultiplier = 0.85m;
    internal const decimal SilverMultiplier = 0.92m;

    internal const int ShortEmbroideryMaxLength = 3;   // e.g. initials "AMR"
    internal const decimal ShortEmbroiderySurcharge = 4.50m;
    internal const decimal LongEmbroiderySurcharge = 8.00m;

    public decimal PriceUnit(decimal basePrice, SchoolTier tier, string? embroidery)
    {
        if (basePrice < 0)
            throw new ArgumentOutOfRangeException(nameof(basePrice), "Base price cannot be negative.");

        var price = tier switch
        {
            SchoolTier.Gold => basePrice * GoldMultiplier,
            SchoolTier.Silver => basePrice * SilverMultiplier,
            _ => basePrice
        };

        if (!string.IsNullOrEmpty(embroidery))
        {
            price += embroidery.Length <= ShortEmbroideryMaxLength
                ? ShortEmbroiderySurcharge
                : LongEmbroiderySurcharge;
        }

        // Money is rounded once, per unit, away from zero — matching how the
        // payment provider expects amounts. The legacy code never rounded,
        // which produced sub-penny totals like £16.9915.
        return Math.Round(price, 2, MidpointRounding.AwayFromZero);
    }
}
