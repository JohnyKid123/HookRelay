namespace HookRelay.Core.Entities;

public sealed class Subscription
{
    public Guid Id { get; set; }
    public string TargetUrl { get; set; } = string.Empty;
    public List<string> EventTypes { get; set; } = [];
    public string Secret { get; set; } = string.Empty;
    public int MaxAttempts { get; set; }
    public int TimeoutSeconds { get; set; }
    public Dictionary<string, string> CustomHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<Delivery> Deliveries { get; set; } = new List<Delivery>();
    public EndpointCircuit? Circuit { get; set; }
}
