namespace OrderHub.Orders;

/// <summary>A single line on a parent's back-to-school order.</summary>
public sealed record OrderLine(string Sku, int Quantity, string? Embroidery = null);

/// <summary>The full order submission. Replaces the legacy positional parameters.</summary>
public sealed record OrderRequest(int SchoolId, IReadOnlyList<OrderLine> Lines, string ParentEmail);

/// <summary>School pricing tiers. Legacy stored these as raw strings ("GOLD"/"SILVER").</summary>
public enum SchoolTier
{
    Standard,
    Silver,
    Gold
}

/// <summary>
/// Typed outcome instead of the legacy "OK" / "FAIL: ..." strings, so callers
/// can branch on a reason rather than parsing prose.
/// </summary>
public enum OrderFailureReason
{
    SchoolNotFound,
    ProductNotFound,
    OutOfStock,
    PaymentDeclined,
    InvalidRequest
}

public sealed record OrderResult
{
    public bool Succeeded { get; }
    public decimal Total { get; }
    public string? PaymentIntentId { get; }
    public OrderFailureReason? FailureReason { get; }
    public string? FailureDetail { get; }

    private OrderResult(bool succeeded, decimal total, string? paymentIntentId,
        OrderFailureReason? reason, string? detail)
        => (Succeeded, Total, PaymentIntentId, FailureReason, FailureDetail)
         = (succeeded, total, paymentIntentId, reason, detail);

    public static OrderResult Success(decimal total, string paymentIntentId)
        => new(true, total, paymentIntentId, null, null);

    public static OrderResult Failure(OrderFailureReason reason, string detail)
        => new(false, 0m, null, reason, detail);
}
