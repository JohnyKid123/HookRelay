using HookRelay.Core.Security;

namespace HookRelay.UnitTests;

public sealed class HmacSignerTests
{
    private const string Secret = "whsec_test_secret_value";
    private const string Payload = """{"orderId":"ord_123","total":42}""";

    [Fact]
    public void Sign_ProducesStableSha256PrefixedHex()
    {
        var signature = HmacSigner.Sign(Secret, 1_700_000_000, Payload);

        Assert.StartsWith("sha256=", signature, StringComparison.Ordinal);
        Assert.Equal(7 + 64, signature.Length);
        Assert.Equal(signature, HmacSigner.Sign(Secret, 1_700_000_000, Payload));
    }

    [Fact]
    public void Verify_AcceptsValidSignature()
    {
        var signature = HmacSigner.Sign(Secret, 1_700_000_000, Payload);

        Assert.True(HmacSigner.Verify(Secret, 1_700_000_000, Payload, signature));
    }

    [Fact]
    public void Verify_RejectsTamperedPayload()
    {
        var signature = HmacSigner.Sign(Secret, 1_700_000_000, Payload);

        Assert.False(HmacSigner.Verify(Secret, 1_700_000_000, """{"orderId":"ord_999"}""", signature));
    }

    [Fact]
    public void Verify_RejectsWrongSecret()
    {
        var signature = HmacSigner.Sign(Secret, 1_700_000_000, Payload);

        Assert.False(HmacSigner.Verify("different-secret", 1_700_000_000, Payload, signature));
    }

    [Fact]
    public void Verify_RejectsTamperedSignatureUsingConstantTimeComparison()
    {
        var signature = HmacSigner.Sign(Secret, 1_700_000_000, Payload);
        var tampered = signature[..^1] + (signature[^1] == 'a' ? 'b' : 'a');

        Assert.False(HmacSigner.Verify(Secret, 1_700_000_000, Payload, tampered));
        Assert.False(HmacSigner.FixedTimeEquals(signature, tampered));
        Assert.True(HmacSigner.FixedTimeEquals(signature, signature));
    }

    [Fact]
    public void Verify_RejectsExpiredTimestampWhenToleranceProvided()
    {
        var timestamp = 1_700_000_000L;
        var signature = HmacSigner.Sign(Secret, timestamp, Payload);
        var now = DateTimeOffset.FromUnixTimeSeconds(timestamp).AddMinutes(10);

        Assert.False(HmacSigner.Verify(Secret, timestamp, Payload, signature, TimeSpan.FromMinutes(5), now));
        Assert.True(HmacSigner.Verify(Secret, timestamp, Payload, signature, TimeSpan.FromMinutes(15), now));
    }

    [Fact]
    public void GenerateSecret_ReturnsHexOfRequestedEntropy()
    {
        var secret = HmacSigner.GenerateSecret();

        Assert.Equal(64, secret.Length);
        Assert.Matches("^[0-9a-f]+$", secret);
        Assert.NotEqual(secret, HmacSigner.GenerateSecret());
    }
}
