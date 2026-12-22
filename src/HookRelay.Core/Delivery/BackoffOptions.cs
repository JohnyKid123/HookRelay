namespace HookRelay.Core.Delivery;

public sealed class BackoffOptions
{
    public int BaseDelayMs { get; set; } = 1_000;
    public int MaxDelayMs { get; set; } = 60_000;
    public double JitterFactor { get; set; } = 0.2;
}
