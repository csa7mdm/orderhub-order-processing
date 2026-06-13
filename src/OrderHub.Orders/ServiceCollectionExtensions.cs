using Microsoft.Extensions.DependencyInjection;
using OrderHub.Orders.Infrastructure;
using OrderHub.Orders.Pricing;

namespace OrderHub.Orders;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// One-line registration for the host (new minimal API, or the interop
    /// facade the legacy WebForms app calls during the strangler migration).
    /// </summary>
    public static IServiceCollection AddOrderProcessing(this IServiceCollection services)
    {
        services.AddSingleton<IPricingService, PricingService>();
        services.AddScoped<ISchoolRepository, SqlSchoolRepository>();
        services.AddScoped<IProductCatalog, SqlProductCatalog>();
        services.AddScoped<IStockService, SqlStockService>();
        services.AddScoped<IOrderNotifier, SmtpOrderNotifier>();
        services.AddScoped<OrderProcessor>();

        services.AddHttpClient<IPaymentGateway, HttpPaymentGateway>(c =>
            c.Timeout = TimeSpan.FromSeconds(10));

        return services;
    }
}
