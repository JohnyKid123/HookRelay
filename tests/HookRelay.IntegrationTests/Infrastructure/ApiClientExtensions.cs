using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using HookRelay.Api.Contracts;
using HookRelay.Core.Enums;

namespace HookRelay.IntegrationTests.Infrastructure;

internal static class ApiClientExtensions
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<SubscriptionResponse> CreateSubscriptionAsync(
        this HttpClient client,
        string targetUrl,
        IEnumerable<string>? eventTypes = null,
        string? secret = "integration-test-secret",
        int? maxAttempts = 5,
        int? timeoutSeconds = 5)
    {
        var response = await client.PostAsJsonAsync("/api/subscriptions", new
        {
            targetUrl,
            eventTypes = eventTypes ?? ["order.*"],
            secret,
            maxAttempts,
            timeoutSeconds
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<SubscriptionResponse>(JsonOptions);
        Assert.NotNull(created);
        return created;
    }

    public static async Task<IngestEventResponse> IngestAsync(
        this HttpClient client,
        string eventType,
        object payload,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/events")
        {
            Content = JsonContent.Create(new { eventType, payload })
        };
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var ingested = await response.Content.ReadFromJsonAsync<IngestEventResponse>(JsonOptions);
        Assert.NotNull(ingested);
        return ingested;
    }

    public static async Task<EventResponse> GetEventAsync(this HttpClient client, Guid eventId)
    {
        var response = await client.GetAsync($"/api/events/{eventId}");
        response.EnsureSuccessStatusCode();
        var webhookEvent = await response.Content.ReadFromJsonAsync<EventResponse>(JsonOptions);
        Assert.NotNull(webhookEvent);
        return webhookEvent;
    }

    public static async Task<DeliverySummaryResponse> WaitForDeliveryStatusAsync(
        this HttpClient client,
        Guid eventId,
        DeliveryStatus status,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        DeliverySummaryResponse? last = null;

        while (DateTime.UtcNow < deadline)
        {
            var webhookEvent = await client.GetEventAsync(eventId);
            last = webhookEvent.Deliveries.FirstOrDefault();
            if (last is not null && last.Status == status)
            {
                return last;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException(
            $"Timed out waiting for delivery of event {eventId} to reach {status}. Last status: {last?.Status.ToString() ?? "none"}.");
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null, string? message = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException(message ?? "Timed out waiting for condition.");
    }
}
