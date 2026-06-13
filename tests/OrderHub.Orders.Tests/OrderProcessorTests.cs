using Microsoft.Extensions.Logging;
using OrderHub.Orders.Pricing;
using Xunit;

namespace OrderHub.Orders.Tests;

/// <summary>
/// Orchestration tests for <see cref="OrderProcessor"/> using hand-rolled
/// fakes (consistent with the dependency-free test project). Each fake
/// records whether it was called, so the tests can assert not just the
/// failure reason but that the pipeline short-circuited *before* touching
/// downstream dependencies — e.g. a failed stock check must never reach the
/// payment gateway.
/// </summary>
public class OrderProcessorTests
{
    // ---- Fakes -------------------------------------------------------

    private sealed class FakeSchools(SchoolTier? tier) : ISchoolRepository
    {
        public bool WasCalled { get; private set; }
        public Task<SchoolTier?> GetTierAsync(int schoolId, CancellationToken ct = default)
        {
            WasCalled = true;
            return Task.FromResult(tier);
        }
    }

    private sealed class FakeCatalog(Dictionary<string, decimal> prices) : IProductCatalog
    {
        public bool WasCalled { get; private set; }
        public Task<decimal?> GetBasePriceAsync(string sku, CancellationToken ct = default)
        {
            WasCalled = true;
            return Task.FromResult(prices.TryGetValue(sku, out var p) ? (decimal?)p : null);
        }
    }

    private sealed class FakeStock(Dictionary<string, int> levels) : IStockService
    {
        public bool WasCalled { get; private set; }
        public Task<int> GetAvailableQuantityAsync(string sku, CancellationToken ct = default)
        {
            WasCalled = true;
            return Task.FromResult(levels.GetValueOrDefault(sku));
        }
    }

    private sealed class FakePayments(string? intentId) : IPaymentGateway
    {
        public bool WasCalled { get; private set; }
        public decimal? AmountCharged { get; private set; }
        public Task<string?> CreateIntentAsync(decimal amount, string customerEmail, CancellationToken ct = default)
        {
            WasCalled = true;
            AmountCharged = amount;
            return Task.FromResult(intentId);
        }
    }

    private sealed class FakeNotifier(bool throws = false) : IOrderNotifier
    {
        public bool WasCalled { get; private set; }
        public Task SendConfirmationAsync(string parentEmail, decimal total, CancellationToken ct = default)
        {
            WasCalled = true;
            return throws
                ? Task.FromException(new InvalidOperationException("SMTP down"))
                : Task.CompletedTask;
        }
    }

    private sealed class CapturingLogger : ILogger<OrderProcessor>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    // ---- Harness -----------------------------------------------------

    private static readonly Dictionary<string, decimal> DefaultPrices = new()
    {
        ["POLO"] = 20.00m,
        ["JUMPER"] = 10.00m,
        ["CAP"] = 19.99m
    };

    private static readonly Dictionary<string, int> DefaultStock = new()
    {
        ["POLO"] = 100,
        ["JUMPER"] = 100,
        ["CAP"] = 100
    };

    private readonly FakeCatalog _catalog = new(DefaultPrices);
    private readonly FakeStock _stock = new(DefaultStock);
    private readonly FakeNotifier _notifier = new();
    private readonly CapturingLogger _logger = new();

    private static OrderRequest ValidRequest(params OrderLine[] lines)
        => new(SchoolId: 1,
               Lines: lines.Length > 0 ? lines : [new OrderLine("POLO", 1)],
               ParentEmail: "parent@example.co.uk");

    // ---- Validation: fail fast, touch nothing -------------------------

    public static TheoryData<OrderRequest, string> InvalidRequests => new()
    {
        { new OrderRequest(1, [], "parent@example.co.uk"), "empty lines" },
        { new OrderRequest(1, [new OrderLine("POLO", 0)], "parent@example.co.uk"), "quantity zero" },
        { new OrderRequest(1, [new OrderLine("POLO", -3)], "parent@example.co.uk"), "quantity negative" },
        { new OrderRequest(1, [new OrderLine("   ", 1)], "parent@example.co.uk"), "whitespace SKU" },
        { new OrderRequest(1, [new OrderLine("POLO", 1)], "not-an-email"), "email without @" }
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_request_fails_without_touching_any_dependency(
        OrderRequest request, string because)
    {
        var schools = new FakeSchools(SchoolTier.Standard);
        var payments = new FakePayments("pi_123");
        var processor = new OrderProcessor(
            schools, _catalog, _stock, new PricingService(), payments, _notifier, _logger);

        var result = await processor.ProcessAsync(request);

        Assert.False(result.Succeeded);
        Assert.Equal(OrderFailureReason.InvalidRequest, result.FailureReason);
        Assert.False(schools.WasCalled, $"school lookup ran for: {because}");
        Assert.False(_catalog.WasCalled, $"catalog ran for: {because}");
        Assert.False(_stock.WasCalled, $"stock ran for: {because}");
        Assert.False(payments.WasCalled, $"payment ran for: {because}");
        Assert.False(_notifier.WasCalled, $"notifier ran for: {because}");
    }

    // ---- Lookup and stock failures ------------------------------------

    [Fact]
    public async Task Unknown_school_fails_with_SchoolNotFound_and_never_reaches_payment()
    {
        var payments = new FakePayments("pi_123");
        var processor = new OrderProcessor(
            new FakeSchools(tier: null), _catalog, _stock,
            new PricingService(), payments, _notifier, _logger);

        var result = await processor.ProcessAsync(ValidRequest());

        Assert.False(result.Succeeded);
        Assert.Equal(OrderFailureReason.SchoolNotFound, result.FailureReason);
        Assert.False(payments.WasCalled);
    }

    [Fact]
    public async Task Unknown_sku_fails_with_ProductNotFound()
    {
        var payments = new FakePayments("pi_123");
        var processor = new OrderProcessor(
            new FakeSchools(SchoolTier.Standard), _catalog, _stock,
            new PricingService(), payments, _notifier, _logger);

        var result = await processor.ProcessAsync(
            ValidRequest(new OrderLine("NO-SUCH-SKU", 1)));

        Assert.False(result.Succeeded);
        Assert.Equal(OrderFailureReason.ProductNotFound, result.FailureReason);
        Assert.False(payments.WasCalled);
    }

    [Fact]
    public async Task Insufficient_stock_fails_with_OutOfStock_and_never_reaches_payment()
    {
        var payments = new FakePayments("pi_123");
        var lowStock = new FakeStock(new Dictionary<string, int> { ["POLO"] = 2 });
        var processor = new OrderProcessor(
            new FakeSchools(SchoolTier.Standard), _catalog, lowStock,
            new PricingService(), payments, _notifier, _logger);

        var result = await processor.ProcessAsync(
            ValidRequest(new OrderLine("POLO", 3)));

        Assert.False(result.Succeeded);
        Assert.Equal(OrderFailureReason.OutOfStock, result.FailureReason);
        Assert.False(payments.WasCalled);
    }

    // ---- Payment and notification ------------------------------------

    [Fact]
    public async Task Declined_payment_fails_with_PaymentDeclined_and_never_notifies()
    {
        var processor = new OrderProcessor(
            new FakeSchools(SchoolTier.Standard), _catalog, _stock,
            new PricingService(), new FakePayments(intentId: null), _notifier, _logger);

        var result = await processor.ProcessAsync(ValidRequest());

        Assert.False(result.Succeeded);
        Assert.Equal(OrderFailureReason.PaymentDeclined, result.FailureReason);
        Assert.False(_notifier.WasCalled);
    }

    [Fact]
    public async Task Happy_path_succeeds_with_correct_multi_line_total()
    {
        // Gold tier, three lines exercising both embroidery rates, no
        // embroidery, quantity > 1 and the rounding case in one order:
        //   POLO   20.00 -> (20.00*0.85)+4.50 = 21.50 x2 = 43.00
        //   JUMPER 10.00 -> (10.00*0.85)+8.00 = 16.50 x3 = 49.50
        //   CAP    19.99 -> 16.9915 -> 16.99       x1 = 16.99
        var payments = new FakePayments("pi_123");
        var processor = new OrderProcessor(
            new FakeSchools(SchoolTier.Gold), _catalog, _stock,
            new PricingService(), payments, _notifier, _logger);

        var result = await processor.ProcessAsync(ValidRequest(
            new OrderLine("POLO", 2, "AMR"),
            new OrderLine("JUMPER", 3, "Ahmed"),
            new OrderLine("CAP", 1)));

        Assert.True(result.Succeeded);
        Assert.Equal(109.49m, result.Total);
        Assert.Equal("pi_123", result.PaymentIntentId);
        Assert.Equal(109.49m, payments.AmountCharged);
        Assert.True(_notifier.WasCalled);
    }

    [Fact]
    public async Task Notifier_failure_is_logged_but_paid_order_still_succeeds()
    {
        var failingNotifier = new FakeNotifier(throws: true);
        var processor = new OrderProcessor(
            new FakeSchools(SchoolTier.Standard), _catalog, _stock,
            new PricingService(), new FakePayments("pi_123"), failingNotifier, _logger);

        var result = await processor.ProcessAsync(ValidRequest());

        Assert.True(result.Succeeded);
        Assert.Equal("pi_123", result.PaymentIntentId);
        Assert.Contains(_logger.Entries,
            e => e.Level == LogLevel.Error && e.Message.Contains("confirmation email"));
    }
}
