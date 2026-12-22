using HookRelay.Core.Entities;
using HookRelay.Core.Enums;

namespace HookRelay.Infrastructure.Services;

public sealed record CreateSubscriptionCommand(
    string TargetUrl,
    IReadOnlyList<string> EventTypes,
    string? Secret,
    int? MaxAttempts,
    int? TimeoutSeconds,
    IReadOnlyDictionary<string, string>? CustomHeaders);

public sealed record UpdateSubscriptionCommand(
    string? TargetUrl,
    IReadOnlyList<string>? EventTypes,
    int? MaxAttempts,
    int? TimeoutSeconds,
    IReadOnlyDictionary<string, string>? CustomHeaders,
    bool? IsActive);

public sealed record IngestEventCommand(
    string EventType,
    string PayloadJson,
    string? IdempotencyKey);

public sealed record IngestEventResult(WebhookEvent Event, bool Created, int DeliveryCount);

public sealed record DeliveryQuery(
    DeliveryStatus? Status,
    Guid? SubscriptionId,
    Guid? EventId,
    int Page,
    int PageSize);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record MetricsSnapshot(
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
    double SuccessRate);
