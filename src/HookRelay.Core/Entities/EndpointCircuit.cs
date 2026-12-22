using HookRelay.Core.Enums;

namespace HookRelay.Core.Entities;

public sealed class EndpointCircuit
{
    public Guid SubscriptionId { get; set; }
    public CircuitState State { get; set; } = CircuitState.Closed;
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset? OpenedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Subscription? Subscription { get; set; }
}
