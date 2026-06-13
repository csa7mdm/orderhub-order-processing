using OrderHub.Orders;
using OrderHub.Orders.Pricing;
using Xunit;

namespace OrderHub.Orders.Tests;

/// <summary>
/// The business rule I consider most important: unit pricing —
/// tier discount applied first, embroidery surcharge added after,
/// never discounted. This is the line item parents are charged, and it is
/// the rule most likely to silently drift during a rewrite because the
/// legacy version lives in an untested if/else chain. These tests act as
/// characterisation tests pinning legacy behaviour before cutover.
/// </summary>
public class PricingServiceTests
{
    private readonly PricingService _pricing = new();

    [Theory]
    // Tier discounts, no embroidery
    [InlineData(20.00, SchoolTier.Gold, null, 17.00)]      // 20 * 0.85
    [InlineData(20.00, SchoolTier.Silver, null, 18.40)]    // 20 * 0.92
    [InlineData(20.00, SchoolTier.Standard, null, 20.00)]  // no discount
    // Embroidery surcharge boundaries (<= 3 chars => 4.50, else 8.00)
    [InlineData(20.00, SchoolTier.Standard, "A", 24.50)]     // 1 char — short rate
    [InlineData(20.00, SchoolTier.Standard, "AMR", 24.50)]   // exactly 3 chars
    [InlineData(20.00, SchoolTier.Standard, "Ahme", 28.00)]  // exactly 4 chars — long rate
    [InlineData(20.00, SchoolTier.Standard, "Ahmed", 28.00)] // > 4 chars
    [InlineData(20.00, SchoolTier.Standard, "", 20.00)]      // empty = none
    // The rule that matters most: surcharge is added AFTER the tier
    // discount — embroidery itself is never discounted.
    [InlineData(20.00, SchoolTier.Gold, "AMR", 21.50)]    // (20*0.85)+4.50, NOT (20+4.50)*0.85=20.825
    [InlineData(20.00, SchoolTier.Gold, "Ahmed", 25.00)]  // (20*0.85)+8.00
    [InlineData(10.00, SchoolTier.Silver, "Yara", 17.20)] // (10*0.92)+8.00
    public void PriceUnit_applies_tier_discount_then_embroidery_surcharge(
        decimal basePrice, SchoolTier tier, string? embroidery, decimal expected)
    {
        var actual = _pricing.PriceUnit(basePrice, tier, embroidery);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void PriceUnit_rounds_to_two_decimal_places()
    {
        // 19.99 * 0.85 = 16.9915 — the legacy code passed sub-penny amounts
        // straight to the payment provider.
        var actual = _pricing.PriceUnit(19.99m, SchoolTier.Gold, null);

        Assert.Equal(16.99m, actual);
    }

    [Fact]
    public void PriceUnit_rejects_negative_base_price()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => _pricing.PriceUnit(-0.01m, SchoolTier.Standard, null));

        Assert.Equal("basePrice", ex.ParamName);
    }
}
