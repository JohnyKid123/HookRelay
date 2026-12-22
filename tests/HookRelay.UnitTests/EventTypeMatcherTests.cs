using HookRelay.Core.Matching;

namespace HookRelay.UnitTests;

public sealed class EventTypeMatcherTests
{
    [Theory]
    [InlineData("order.created", "order.created", true)]
    [InlineData("order.created", "order.updated", false)]
    [InlineData("order.created", "Order.created", false)]
    public void ExactMatch(string eventType, string pattern, bool expected)
    {
        Assert.Equal(expected, EventTypeMatcher.IsMatch(eventType, pattern));
    }

    [Theory]
    [InlineData("order.created", "*", true)]
    [InlineData("payment.failed", "*", true)]
    [InlineData("anything", "*", true)]
    public void CatchAllWildcard(string eventType, string pattern, bool expected)
    {
        Assert.Equal(expected, EventTypeMatcher.IsMatch(eventType, pattern));
    }

    [Theory]
    [InlineData("order.created", "order.*", true)]
    [InlineData("order.updated", "order.*", true)]
    [InlineData("order.item.added", "order.*", true)]
    [InlineData("order", "order.*", false)]
    [InlineData("orders.created", "order.*", false)]
    [InlineData("payment.created", "order.*", false)]
    public void PrefixWildcard(string eventType, string pattern, bool expected)
    {
        Assert.Equal(expected, EventTypeMatcher.IsMatch(eventType, pattern));
    }

    [Fact]
    public void IsMatchAny_SucceedsWhenAnyPatternMatches()
    {
        var patterns = new[] { "payment.failed", "order.*" };

        Assert.True(EventTypeMatcher.IsMatchAny("order.created", patterns));
        Assert.True(EventTypeMatcher.IsMatchAny("payment.failed", patterns));
        Assert.False(EventTypeMatcher.IsMatchAny("user.created", patterns));
    }

    [Theory]
    [InlineData("", "order.*")]
    [InlineData("order.created", "")]
    [InlineData("order.created", ".*")]
    public void RejectsEmptyOrInvalidPatterns(string eventType, string pattern)
    {
        Assert.False(EventTypeMatcher.IsMatch(eventType, pattern));
    }
}
