using System.Text.Json;
using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Infrastructure.Services;

namespace HookRelay.Api.Contracts;

public sealed class CreateSubscriptionRequest
{
    public string TargetUrl { get; set; } = string.Empty;
    public List<string> EventTypes { get; set; } = [];
    public string? Secret { get; set; }
    public int? MaxAttempts { get; set; }
    public int? TimeoutSeconds { get; set; }
    public Dictionary<string, string>? CustomHeaders { get; set; }
}

public sealed class UpdateSubscriptionRequest
{
    public string? TargetUrl { get; set; }
    public List<string>? EventTypes { get; set; }
    public int? MaxAttempts { get; set; }
    public int? TimeoutSeconds { get; set; }
    public Dictionary<string, string>? CustomHeaders { get; set; }
    public bool? IsActive { get; set; }
}

public sealed class IngestEventRequest
{
    public string EventType { get; set; } = string.Empty;
    public JsonElement Payload { get; set; }
}

public sealed record SubscriptionResponse(
    Guid Id,
    string TargetUrl,
    IReadOnlyList<string> EventTypes,
    string Secret,
    int MaxAttempts,
    int TimeoutSeconds,
    IReadOnlyDictionary<string, string> CustomHeaders,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static SubscriptionResponse From(Subscription subscription, bool includeSecret = true) => new(
        subscription.Id,
        subscription.TargetUrl,
        subscription.EventTypes,
        includeSecret ? subscription.Secret : string.Empty,
        subscription.MaxAttempts,
        subscription.TimeoutSeconds,
        subscription.CustomHeaders,
        subscription.IsActive,
        subscription.CreatedAt,
        subscription.UpdatedAt);
}

public sealed record DeliverySummaryResponse(
    Guid Id,
    Guid EventId,
    Guid SubscriptionId,
    DeliveryStatus Status,
    int AttemptCount,
    DateTimeOffset NextAttemptAt,
    string? LastError,
    int? LastHttpStatus,
    int? LastLatencyMs,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeliveredAt)
{
    public static DeliverySummaryResponse From(Delivery delivery) => new(
        delivery.Id,
        delivery.EventId,
        delivery.SubscriptionId,
        delivery.Status,
        delivery.AttemptCount,
        delivery.NextAttemptAt,
        delivery.LastError,
        delivery.LastHttpStatus,
        delivery.LastLatencyMs,
        delivery.CreatedAt,
        delivery.UpdatedAt,
        delivery.DeliveredAt);
}

public sealed record EventResponse(
    Guid Id,
    string EventType,
    JsonElement Payload,
    string? IdempotencyKey,
    DateTimeOffset CreatedAt,
    IReadOnlyList<DeliverySummaryResponse> Deliveries)
{
    public static EventResponse From(WebhookEvent webhookEvent)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(webhookEvent.PayloadJson) ? "{}" : webhookEvent.PayloadJson);
        return new EventResponse(
            webhookEvent.Id,
            webhookEvent.EventType,
            document.RootElement.Clone(),
            webhookEvent.IdempotencyKey,
            webhookEvent.CreatedAt,
            webhookEvent.Deliveries.Select(DeliverySummaryResponse.From).ToList());
    }
}

public sealed record IngestEventResponse(
    Guid Id,
    string EventType,
    JsonElement Payload,
    string? IdempotencyKey,
    DateTimeOffset CreatedAt,
    bool Created,
    int DeliveryCount);

public sealed record AttemptResponse(
    Guid Id,
    Guid DeliveryId,
    int AttemptNumber,
    int? HttpStatus,
    int LatencyMs,
    string? ErrorSnippet,
    bool Success,
    DateTimeOffset AttemptedAt)
{
    public static AttemptResponse From(DeliveryAttempt attempt) => new(
        attempt.Id,
        attempt.DeliveryId,
        attempt.AttemptNumber,
        attempt.HttpStatus,
        attempt.LatencyMs,
        attempt.ErrorSnippet,
        attempt.Success,
        attempt.AttemptedAt);
}

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ReplayAllResponse(int Requeued);

public sealed record HealthResponse(string Status, string Database, DateTimeOffset CheckedAt);

public sealed record MetricsResponse(
    long TotalEvents,
    long TotalDeliveries,
    long Pending,
    long InFlight,
    long Retrying,
    long Delivered,
    long DeadLettered,
    long TotalSubscriptions,
    long ActiveSubscriptions,
    double AverageLatencyMs,
    double SuccessRate)
{
    public static MetricsResponse From(MetricsSnapshot snapshot) => new(
        snapshot.TotalEvents,
        snapshot.TotalDeliveries,
        snapshot.Pending,
        snapshot.InFlight,
        snapshot.Retrying,
        snapshot.Delivered,
        snapshot.DeadLettered,
        snapshot.TotalSubscriptions,
        snapshot.ActiveSubscriptions,
        Math.Round(snapshot.AverageLatencyMs, 2),
        Math.Round(snapshot.SuccessRate, 4));
}
