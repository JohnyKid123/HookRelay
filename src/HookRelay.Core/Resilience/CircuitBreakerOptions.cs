namespace HookRelay.Core.Resilience;

public sealed class CircuitBreakerOptions
{
    public int FailureThreshold { get; set; } = 5;
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromSeconds(30);
}
