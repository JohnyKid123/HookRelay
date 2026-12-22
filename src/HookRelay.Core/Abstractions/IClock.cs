namespace HookRelay.Core.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
