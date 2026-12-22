using HookRelay.Core.Abstractions;
using HookRelay.Core.Delivery;

namespace HookRelay.UnitTests;

public sealed class BackoffCalculatorTests
{
    [Fact]
    public void FirstAttempt_StaysWithinBaseDelayAndJitterBounds()
    {
        var calculator = CreateCalculator(jitter: 0.2, randomValue: 0);
        var (min, max) = calculator.GetDelayBounds(1);

        Assert.Equal(1000, min);
        Assert.Equal(1200, max);

        var delay = calculator.ComputeDelay(1);
        Assert.InRange(delay.TotalMilliseconds, min, max);
        Assert.Equal(min, delay.TotalMilliseconds);
    }

    [Fact]
    public void MaxJitter_UsesUpperBound()
    {
        var calculator = CreateCalculator(jitter: 0.25, randomValue: 0.999999);
        var delay = calculator.ComputeDelay(1);
        var (min, max) = calculator.GetDelayBounds(1);

        Assert.Equal(1000, min);
        Assert.Equal(1250, max);
        Assert.InRange(delay.TotalMilliseconds, min, max);
        Assert.True(delay.TotalMilliseconds > 1249);
    }

    [Theory]
    [InlineData(1, 1000, 1200)]
    [InlineData(2, 2000, 2400)]
    [InlineData(3, 4000, 4800)]
    [InlineData(4, 8000, 9600)]
    public void ExponentialGrowth_DoublesUntilCap(int attempt, double expectedMin, double expectedMax)
    {
        var calculator = CreateCalculator(jitter: 0.2, randomValue: 0.5);
        var (min, max) = calculator.GetDelayBounds(attempt);

        Assert.Equal(expectedMin, min);
        Assert.Equal(expectedMax, max);
        Assert.InRange(calculator.ComputeDelay(attempt).TotalMilliseconds, min, max);
    }

    [Fact]
    public void Delay_IsCappedAtMaxDelayPlusJitter()
    {
        var calculator = CreateCalculator(jitter: 0.2, randomValue: 1.0 - double.Epsilon, maxDelayMs: 5000);
        var (min, max) = calculator.GetDelayBounds(10);

        Assert.Equal(5000, min);
        Assert.Equal(6000, max);
        Assert.InRange(calculator.ComputeDelay(10).TotalMilliseconds, min, max);
    }

    [Fact]
    public void ZeroJitter_ReturnsExactExponentialDelay()
    {
        var calculator = CreateCalculator(jitter: 0, randomValue: 0.7);

        Assert.Equal(1000, calculator.ComputeDelay(1).TotalMilliseconds);
        Assert.Equal(2000, calculator.ComputeDelay(2).TotalMilliseconds);
        Assert.Equal(4000, calculator.ComputeDelay(3).TotalMilliseconds);
    }

    [Fact]
    public void RejectsNonPositiveAttemptNumbers()
    {
        var calculator = CreateCalculator(jitter: 0.2, randomValue: 0.1);

        Assert.Throws<ArgumentOutOfRangeException>(() => calculator.ComputeDelay(0));
    }

    private static BackoffCalculator CreateCalculator(double jitter, double randomValue, int maxDelayMs = 60_000) =>
        new(new BackoffOptions
        {
            BaseDelayMs = 1000,
            MaxDelayMs = maxDelayMs,
            JitterFactor = jitter
        }, new FixedRandom(randomValue));

    private sealed class FixedRandom(double value) : IRandomSource
    {
        public double NextDouble() => value;
    }
}
