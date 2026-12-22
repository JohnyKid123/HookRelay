namespace HookRelay.Core.Matching;

/// <summary>
/// Matches event types against subscription patterns.
/// Supported patterns: exact (<c>order.created</c>), prefix wildcard (<c>order.*</c>), and catch-all (<c>*</c>).
/// </summary>
public static class EventTypeMatcher
{
    public static bool IsMatch(string eventType, string pattern)
    {
        if (string.IsNullOrWhiteSpace(eventType) || string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        eventType = eventType.Trim();
        pattern = pattern.Trim();

        if (pattern == "*")
        {
            return true;
        }

        if (pattern.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = pattern[..^2];
            if (prefix.Length == 0)
            {
                return false;
            }

            return eventType.StartsWith(prefix + ".", StringComparison.Ordinal);
        }

        return string.Equals(eventType, pattern, StringComparison.Ordinal);
    }

    public static bool IsMatchAny(string eventType, IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        return patterns.Any(pattern => IsMatch(eventType, pattern));
    }
}
