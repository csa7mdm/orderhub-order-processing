using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace OrderHub.Orders.Infrastructure;

public sealed class OrderHubDbOptions
{
    public required string ConnectionString { get; init; }
}

/// <summary>
/// Direct ADO.NET implementations, kept deliberately close to the legacy
/// queries so behaviour is easy to verify during migration — but with the
/// two fixes that matter: parameterised SQL (the legacy concatenation was
/// injectable from the public order form) and async I/O.
/// In a later phase this moves to EF Core / Dapper; that's an optimisation,
/// not a correctness fix, so it doesn't belong in the first cutover.
/// </summary>
public sealed class SqlSchoolRepository(IOptions<OrderHubDbOptions> options) : ISchoolRepository
{
    public async Task<SchoolTier?> GetTierAsync(int schoolId, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(options.Value.ConnectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand("SELECT TierCode FROM Schools WHERE Id = @Id", conn);
        cmd.Parameters.AddWithValue("@Id", schoolId);

        return await cmd.ExecuteScalarAsync(ct) switch
        {
            "GOLD" => SchoolTier.Gold,
            "SILVER" => SchoolTier.Silver,
            string => SchoolTier.Standard,
            _ => null
        };
    }
}

public sealed class SqlProductCatalog(IOptions<OrderHubDbOptions> options) : IProductCatalog
{
    public async Task<decimal?> GetBasePriceAsync(string sku, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(options.Value.ConnectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand("SELECT BasePrice FROM Products WHERE Sku = @Sku", conn);
        cmd.Parameters.AddWithValue("@Sku", sku);

        return await cmd.ExecuteScalarAsync(ct) as decimal?;
    }
}

public sealed class SqlStockService(IOptions<OrderHubDbOptions> options) : IStockService
{
    public async Task<int> GetAvailableQuantityAsync(string sku, CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(options.Value.ConnectionString);
        await conn.OpenAsync(ct);

        await using var cmd = new SqlCommand("SELECT Qty FROM Stock WHERE Sku = @Sku", conn);
        cmd.Parameters.AddWithValue("@Sku", sku);

        return await cmd.ExecuteScalarAsync(ct) as int? ?? 0;
    }
}
