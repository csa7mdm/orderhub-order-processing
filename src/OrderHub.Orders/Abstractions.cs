namespace OrderHub.Orders;

/// <summary>
/// Each interface is a seam: the legacy class welded data access, payment and
/// email into one method, which is why it could never be unit tested. These
/// are the contracts the strangler-fig migration replaces one at a time.
/// </summary>
public interface ISchoolRepository
{
    Task<SchoolTier?> GetTierAsync(int schoolId, CancellationToken ct = default);
}

public interface IProductCatalog
{
    /// <returns>Base price for the SKU, or null if the SKU does not exist
    /// (the legacy code would throw a NullReferenceException here).</returns>
    Task<decimal?> GetBasePriceAsync(string sku, CancellationToken ct = default);
}

public interface IStockService
{
    Task<int> GetAvailableQuantityAsync(string sku, CancellationToken ct = default);
}

public interface IPaymentGateway
{
    /// <returns>The payment intent id on success, null on decline/failure.</returns>
    Task<string?> CreateIntentAsync(decimal amount, string customerEmail, CancellationToken ct = default);
}

public interface IOrderNotifier
{
    Task SendConfirmationAsync(string parentEmail, decimal total, CancellationToken ct = default);
}
