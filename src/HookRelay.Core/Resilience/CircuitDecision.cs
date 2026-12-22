namespace HookRelay.Core.Resilience;

public readonly record struct CircuitDecision(bool AllowRequest, DateTimeOffset? RetryAt)
{
    public static CircuitDecision Allow() => new(true, null);

    public static CircuitDecision Deny(DateTimeOffset retryAt) => new(false, retryAt);
}
