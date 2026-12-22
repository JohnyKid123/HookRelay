using HookRelay.Core.Entities;
using HookRelay.Core.Enums;

namespace HookRelay.Core.Resilience;

/// <summary>
/// Per-endpoint circuit breaker: Closed → Open after consecutive failures,
/// Open → HalfOpen after cooldown, HalfOpen → Closed on success or Open on failure.
/// </summary>
public static class CircuitBreaker
{
    public static CircuitDecision Evaluate(EndpointCircuit circuit, DateTimeOffset utcNow, CircuitBreakerOptions options)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        ArgumentNullException.ThrowIfNull(options);

        if (circuit.State == CircuitState.Open)
        {
            var openedAt = circuit.OpenedAt ?? utcNow;
            var reopenAt = openedAt + options.Cooldown;
            if (utcNow >= reopenAt)
            {
                circuit.State = CircuitState.HalfOpen;
                circuit.UpdatedAt = utcNow;
                return CircuitDecision.Allow();
            }

            return CircuitDecision.Deny(reopenAt);
        }

        return CircuitDecision.Allow();
    }

    public static void RecordSuccess(EndpointCircuit circuit, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(circuit);

        circuit.State = CircuitState.Closed;
        circuit.ConsecutiveFailures = 0;
        circuit.OpenedAt = null;
        circuit.UpdatedAt = utcNow;
    }

    public static void RecordFailure(EndpointCircuit circuit, DateTimeOffset utcNow, CircuitBreakerOptions options)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        ArgumentNullException.ThrowIfNull(options);

        circuit.ConsecutiveFailures++;
        circuit.UpdatedAt = utcNow;

        var shouldOpen = circuit.State == CircuitState.HalfOpen
            || circuit.ConsecutiveFailures >= options.FailureThreshold;

        if (shouldOpen)
        {
            circuit.State = CircuitState.Open;
            circuit.OpenedAt = utcNow;
        }
    }
}
