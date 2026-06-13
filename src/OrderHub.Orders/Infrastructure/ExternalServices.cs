using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace OrderHub.Orders.Infrastructure;

public sealed class PaymentOptions
{
    public required Uri IntentsEndpoint { get; init; }
}

/// <summary>
/// Uses an injected HttpClient (registered via AddHttpClient) instead of the
/// legacy new HttpClient() per order — which leaks sockets and is one of the
/// first things to fall over under August peak traffic.
/// </summary>
public sealed class HttpPaymentGateway(HttpClient http, IOptions<PaymentOptions> options) : IPaymentGateway
{
    public async Task<string?> CreateIntentAsync(decimal amount, string customerEmail, CancellationToken ct = default)
    {
        // Form values are encoded — the legacy string concatenation broke on
        // any '&' or '+' in an email address and corrupted the amount field.
        var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["amount"] = amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            ["email"] = customerEmail
        });

        using var response = await http.PostAsync(options.Value.IntentsEndpoint, body, ct);
        if (!response.IsSuccessStatusCode)
            return null;

        // Real provider returns an intent id in the response payload; the
        // contract here is the seam Q4's payment service will own.
        return await response.Content.ReadAsStringAsync(ct);
    }
}

public sealed class SmtpOptions
{
    public required string Host { get; init; }
    public required string FromAddress { get; init; }
}

public sealed class SmtpOrderNotifier(IOptions<SmtpOptions> options) : IOrderNotifier
{
    public async Task SendConfirmationAsync(string parentEmail, decimal total, CancellationToken ct = default)
    {
        using var smtp = new SmtpClient(options.Value.Host);
        using var message = new MailMessage(
            options.Value.FromAddress,
            parentEmail,
            "Order confirmed",
            $"Your order total is \u00a3{total:F2}");

        await smtp.SendMailAsync(message, ct);
    }
}
