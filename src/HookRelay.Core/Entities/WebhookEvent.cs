namespace HookRelay.Core.Entities;

public sealed class WebhookEvent
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string? IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Delivery> Deliveries { get; set; } = new List<Delivery>();
}
