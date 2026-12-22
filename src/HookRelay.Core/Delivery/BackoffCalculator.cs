using HookRelay.Core.Abstractions;

namespace HookRelay.Core.Delivery;

/// <summary>
/// Exponential backoff with additive jitter.
/// Delay for attempt <c>n</c> is in <c>[cap, cap * (1 + jitterFactor)]</c>
/// where <c>cap = min(maxDelay, baseDelay * 2^(n-1))</c>.
/// </summary>
public sealed class BackoffCalculator
{
    private readonly BackoffOptions _options;
    private readonly IRandomSource _random;

    public BackoffCalculator(BackoffOptions options, IRandomSource random)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _random = random ?? throw new ArgumentNullException(nameof(random));

        if (_options.BaseDelayMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "BaseDelayMs must be positive.");
        }

        if (_options.MaxDelayMs < _options.BaseDelayMs)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxDelayMs must be >= BaseDelayMs.");
        }

        if (_options.JitterFactor is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "JitterFactor must be between 0 and 1.");
        }
    }

    public TimeSpan ComputeDelay(int attemptNumber)
    {
        if (attemptNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNumber), "Attempt number is 1-based.");
        }

        var (minMs, maxMs) = GetDelayBounds(attemptNumber);
        var span = maxMs - minMs;
        var delayMs = minMs + (span * _random.NextDouble());
        return TimeSpan.FromMilliseconds(delayMs);
    }

    public (double MinMs, double MaxMs) GetDelayBounds(int attemptNumber)
    {
        if (attemptNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attemptNumber), "Attempt number is 1-based.");
        }

        var exponential = _options.BaseDelayMs * Math.Pow(2, attemptNumber - 1);
        var cap = Math.Min(_options.MaxDelayMs, exponential);
        var max = cap * (1 + _options.JitterFactor);
        return (cap, max);
    }
}
