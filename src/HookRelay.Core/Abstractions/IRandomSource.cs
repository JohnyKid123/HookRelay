namespace HookRelay.Core.Abstractions;

public interface IRandomSource
{
    /// <summary>Returns a value in the range [0.0, 1.0).</summary>
    double NextDouble();
}
