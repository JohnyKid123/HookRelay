using HookRelay.Core.Abstractions;

namespace HookRelay.Core.Time;

public sealed class SystemRandomSource : IRandomSource
{
    public double NextDouble() => Random.Shared.NextDouble();
}
