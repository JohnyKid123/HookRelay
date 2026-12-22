using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Core.Resilience;

namespace HookRelay.UnitTests;

public sealed class CircuitBreakerTests
{
    private static readonly CircuitBreakerOptions Options = new()
    {
        FailureThreshold = 3,
        Cooldown = TimeSpan.FromSeconds(30)
    };

    [Fact]
    public void Closed_AllowsRequests()
    {
        var circuit = NewCircuit();
        var decision = CircuitBreaker.Evaluate(circuit, DateTimeOffset.UtcNow, Options);

        Assert.True(decision.AllowRequest);
        Assert.Equal(CircuitState.Closed, circuit.State);
    }

    [Fact]
    public void ConsecutiveFailures_OpenTheCircuit()
    {
        var circuit = NewCircuit();
        var now = DateTimeOffset.UtcNow;

        CircuitBreaker.RecordFailure(circuit, now, Options);
        CircuitBreaker.RecordFailure(circuit, now, Options);
        Assert.Equal(CircuitState.Closed, circuit.State);

        CircuitBreaker.RecordFailure(circuit, now, Options);
        Assert.Equal(CircuitState.Open, circuit.State);
        Assert.Equal(3, circuit.ConsecutiveFailures);
        Assert.Equal(now, circuit.OpenedAt);
    }

    [Fact]
    public void Open_DeniesRequestsUntilCooldownElapses()
    {
        var circuit = NewCircuit();
        var openedAt = DateTimeOffset.UtcNow;
        Trip(circuit, openedAt);

        var denied = CircuitBreaker.Evaluate(circuit, openedAt.AddSeconds(10), Options);
        Assert.False(denied.AllowRequest);
        Assert.Equal(openedAt.AddSeconds(30), denied.RetryAt);
        Assert.Equal(CircuitState.Open, circuit.State);
    }

    [Fact]
    public void Open_TransitionsToHalfOpenAfterCooldown()
    {
        var circuit = NewCircuit();
        var openedAt = DateTimeOffset.UtcNow;
        Trip(circuit, openedAt);

        var decision = CircuitBreaker.Evaluate(circuit, openedAt.AddSeconds(30), Options);

        Assert.True(decision.AllowRequest);
        Assert.Equal(CircuitState.HalfOpen, circuit.State);
    }

    [Fact]
    public void HalfOpen_SuccessClosesCircuit()
    {
        var circuit = NewCircuit();
        var openedAt = DateTimeOffset.UtcNow;
        Trip(circuit, openedAt);
        CircuitBreaker.Evaluate(circuit, openedAt.AddSeconds(30), Options);

        CircuitBreaker.RecordSuccess(circuit, openedAt.AddSeconds(31));

        Assert.Equal(CircuitState.Closed, circuit.State);
        Assert.Equal(0, circuit.ConsecutiveFailures);
        Assert.Null(circuit.OpenedAt);
    }

    [Fact]
    public void HalfOpen_FailureReopensCircuit()
    {
        var circuit = NewCircuit();
        var openedAt = DateTimeOffset.UtcNow;
        Trip(circuit, openedAt);
        var probeAt = openedAt.AddSeconds(30);
        CircuitBreaker.Evaluate(circuit, probeAt, Options);

        CircuitBreaker.RecordFailure(circuit, probeAt.AddSeconds(1), Options);

        Assert.Equal(CircuitState.Open, circuit.State);
        Assert.Equal(probeAt.AddSeconds(1), circuit.OpenedAt);
    }

    [Fact]
    public void Success_ResetsConsecutiveFailuresWhileClosed()
    {
        var circuit = NewCircuit();
        var now = DateTimeOffset.UtcNow;
        CircuitBreaker.RecordFailure(circuit, now, Options);
        CircuitBreaker.RecordFailure(circuit, now, Options);

        CircuitBreaker.RecordSuccess(circuit, now);

        Assert.Equal(CircuitState.Closed, circuit.State);
        Assert.Equal(0, circuit.ConsecutiveFailures);
    }

    private static EndpointCircuit NewCircuit() => new()
    {
        SubscriptionId = Guid.NewGuid(),
        State = CircuitState.Closed,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static void Trip(EndpointCircuit circuit, DateTimeOffset now)
    {
        CircuitBreaker.RecordFailure(circuit, now, Options);
        CircuitBreaker.RecordFailure(circuit, now, Options);
        CircuitBreaker.RecordFailure(circuit, now, Options);
        Assert.Equal(CircuitState.Open, circuit.State);
    }
}
