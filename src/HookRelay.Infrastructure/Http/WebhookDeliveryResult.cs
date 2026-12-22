namespace HookRelay.Infrastructure.Http;

public sealed record WebhookDeliveryResult(
    bool Success,
    int? HttpStatus,
    int LatencyMs,
    string? ErrorSnippet);
