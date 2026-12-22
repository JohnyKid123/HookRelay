namespace HookRelay.Infrastructure.Options;

public sealed class DeliveryOptions
{
    public const string SectionName = "Delivery";

    public int WorkerCount { get; set; } = 4;
    public int PollIntervalMs { get; set; } = 250;
    public int BatchSize { get; set; } = 20;
    public int ChannelCapacity { get; set; } = 64;
    public int BaseDelayMs { get; set; } = 1_000;
    public int MaxDelayMs { get; set; } = 60_000;
    public double JitterFactor { get; set; } = 0.2;
    public int DefaultMaxAttempts { get; set; } = 5;
    public int DefaultTimeoutSeconds { get; set; } = 10;
    public int CircuitBreakerFailureThreshold { get; set; } = 5;
    public int CircuitBreakerCooldownSeconds { get; set; } = 30;
    public int InFlightRecoverySeconds { get; set; } = 60;
}
