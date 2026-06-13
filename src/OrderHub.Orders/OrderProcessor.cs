using Microsoft.Extensions.Logging;
using OrderHub.Orders.Pricing;

namespace OrderHub.Orders;

/// <summary>
/// .NET 8 replacement for the legacy 1,800-line OrderProcessor's order flow.
///
/// What changed and why:
///  - Async end-to-end. The legacy .Result on HttpClient is a classic
///    thread-pool starvation source under August peak load.
///  - Dependencies are injected. The legacy class newed up SqlConnection,
///    HttpClient and SmtpClient inline — untestable, and a new HttpClient
///    per order exhausts sockets under load.
///  - Data access is behind repositories whose SQL implementations use
///    parameterised queries (see Infrastructure/) — the legacy string
///    concatenation was injectable from the public order form.
///  - Typed OrderResult instead of "FAIL: ..." strings.
///  - Confirmation email failure is logged, not swallowed silently — but it
///    still does not fail a paid order (that legacy behaviour was correct,
///    the silent catch was not).
/// </summary>
public sealed class OrderProcessor(
    ISchoolRepository schools,
    IProductCatalog catalog,
    IStockService stock,
    IPricingService pricing,
    IPaymentGateway payments,
    IOrderNotifier notifier,
    ILogger<OrderProcessor> logger)
{
    public async Task<OrderResult> ProcessAsync(OrderRequest request, CancellationToken ct = default)
    {
        var validationError = Validate(request);
        if (validationError is not null)
            return OrderResult.Failure(OrderFailureReason.InvalidRequest, validationError);

        var tier = await schools.GetTierAsync(request.SchoolId, ct);
        if (tier is null)
            return OrderResult.Failure(OrderFailureReason.SchoolNotFound,
                $"School {request.SchoolId} not found.");

        decimal subtotal = 0m;
        foreach (var line in request.Lines)
        {
            var basePrice = await catalog.GetBasePriceAsync(line.Sku, ct);
            if (basePrice is null)
                return OrderResult.Failure(OrderFailureReason.ProductNotFound,
                    $"Unknown SKU '{line.Sku}'.");

            var available = await stock.GetAvailableQuantityAsync(line.Sku, ct);
            if (available < line.Quantity)
                return OrderResult.Failure(OrderFailureReason.OutOfStock,
                    $"Insufficient stock for '{line.Sku}' (requested {line.Quantity}, available {available}).");

            subtotal += pricing.PriceUnit(basePrice.Value, tier.Value, line.Embroidery) * line.Quantity;
        }

        var paymentIntentId = await payments.CreateIntentAsync(subtotal, request.ParentEmail, ct);
        if (paymentIntentId is null)
            return OrderResult.Failure(OrderFailureReason.PaymentDeclined,
                "Payment provider declined or was unreachable.");

        try
        {
            await notifier.SendConfirmationAsync(request.ParentEmail, subtotal, ct);
        }
        catch (Exception ex)
        {
            // A confirmation email must never fail an order the parent has
            // already paid for — but unlike the legacy empty catch, we make
            // the failure visible so it can be retried/alerted on.
            logger.LogError(ex,
                "Order confirmed (intent {PaymentIntentId}) but confirmation email to {Email} failed",
                paymentIntentId, request.ParentEmail);
        }

        return OrderResult.Success(subtotal, paymentIntentId);
    }

    private static string? Validate(OrderRequest request)
    {
        if (request.Lines is null || request.Lines.Count == 0)
            return "Order contains no lines.";
        if (string.IsNullOrWhiteSpace(request.ParentEmail) || !request.ParentEmail.Contains('@'))
            return "A valid parent email is required.";
        if (request.Lines.Any(l => string.IsNullOrWhiteSpace(l.Sku)))
            return "Every line requires a SKU.";
        if (request.Lines.Any(l => l.Quantity <= 0))
            return "Line quantities must be positive.";
        return null;
    }
}
