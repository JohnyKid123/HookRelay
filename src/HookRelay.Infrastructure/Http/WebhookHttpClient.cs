using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using HookRelay.Core.Abstractions;
using HookRelay.Core.Entities;
using HookRelay.Core.Security;
using Microsoft.Extensions.Logging;

namespace HookRelay.Infrastructure.Http;

public sealed class WebhookHttpClient
{
    public const string HttpClientName = "HookRelay.Webhook";

    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        HmacSigner.SignatureHeaderName,
        HmacSigner.TimestampHeaderName,
        HmacSigner.DeliveryIdHeaderName,
        HmacSigner.EventIdHeaderName,
        HmacSigner.EventTypeHeaderName,
        "Content-Type",
        "Host"
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IClock _clock;
    private readonly ILogger<WebhookHttpClient> _logger;

    public WebhookHttpClient(IHttpClientFactory httpClientFactory, IClock clock, ILogger<WebhookHttpClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _clock = clock;
        _logger = logger;
    }

    public async Task<WebhookDeliveryResult> DeliverAsync(
        Subscription subscription,
        WebhookEvent webhookEvent,
        Delivery delivery,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);
        var timeout = TimeSpan.FromSeconds(Math.Max(1, subscription.TimeoutSeconds));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        var timestamp = _clock.UtcNow.ToUnixTimeSeconds();
        var payload = webhookEvent.PayloadJson;
        var signature = HmacSigner.Sign(subscription.Secret, timestamp, payload);

        using var request = new HttpRequestMessage(HttpMethod.Post, subscription.TargetUrl);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        request.Headers.TryAddWithoutValidation(HmacSigner.SignatureHeaderName, signature);
        request.Headers.TryAddWithoutValidation(HmacSigner.TimestampHeaderName, timestamp.ToString());
        request.Headers.TryAddWithoutValidation(HmacSigner.DeliveryIdHeaderName, delivery.Id.ToString());
        request.Headers.TryAddWithoutValidation(HmacSigner.EventIdHeaderName, webhookEvent.Id.ToString());
        request.Headers.TryAddWithoutValidation(HmacSigner.EventTypeHeaderName, webhookEvent.EventType);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("HookRelay/1.0");

        foreach (var header in subscription.CustomHeaders)
        {
            if (ReservedHeaders.Contains(header.Key) || string.IsNullOrWhiteSpace(header.Key))
            {
                continue;
            }

            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            stopwatch.Stop();

            var status = (int)response.StatusCode;
            var success = status is >= 200 and <= 299;
            string? snippet = null;
            if (!success)
            {
                snippet = await ReadSnippetAsync(response, timeoutCts.Token);
            }

            return new WebhookDeliveryResult(success, status, (int)stopwatch.ElapsedMilliseconds, snippet);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            _logger.LogWarning("Webhook delivery {DeliveryId} to {TargetUrl} timed out after {TimeoutSeconds}s",
                delivery.Id, subscription.TargetUrl, subscription.TimeoutSeconds);
            return new WebhookDeliveryResult(false, null, (int)stopwatch.ElapsedMilliseconds, "Request timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or UriFormatException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "Webhook delivery {DeliveryId} to {TargetUrl} failed", delivery.Id, subscription.TargetUrl);
            return new WebhookDeliveryResult(false, null, (int)stopwatch.ElapsedMilliseconds, Truncate(ex.Message));
        }
    }

    private static async Task<string?> ReadSnippetAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(body))
            {
                return $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
            }

            return Truncate(body);
        }
        catch
        {
            return $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
        }
    }

    private static string Truncate(string value, int maxLength = 512)
    {
        var trimmed = value.ReplaceLineEndings(" ").Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
