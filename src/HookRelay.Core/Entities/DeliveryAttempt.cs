namespace HookRelay.Core.Entities;

public sealed class DeliveryAttempt
{
    public Guid Id { get; set; }
    public Guid DeliveryId { get; set; }
    public int AttemptNumber { get; set; }
    public int? HttpStatus { get; set; }
    public int LatencyMs { get; set; }
    public string? ErrorSnippet { get; set; }
    public bool Success { get; set; }
    public DateTimeOffset AttemptedAt { get; set; }

    public Delivery? Delivery { get; set; }
}
