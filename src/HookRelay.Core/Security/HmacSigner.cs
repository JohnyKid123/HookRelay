using System.Security.Cryptography;
using System.Text;

namespace HookRelay.Core.Security;

/// <summary>
/// HMAC-SHA256 request signing used by HookRelay deliveries.
/// The signed payload is <c>{unixTimestamp}.{rawBody}</c>.
/// </summary>
public static class HmacSigner
{
    public const string SignatureHeaderName = "X-HookRelay-Signature";
    public const string TimestampHeaderName = "X-HookRelay-Timestamp";
    public const string DeliveryIdHeaderName = "X-HookRelay-Delivery-Id";
    public const string EventIdHeaderName = "X-HookRelay-Event-Id";
    public const string EventTypeHeaderName = "X-HookRelay-Event-Type";
    public const string SignaturePrefix = "sha256=";

    public static string Sign(string secret, long unixTimestampSeconds, string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        ArgumentNullException.ThrowIfNull(payload);

        var signedPayload = $"{unixTimestampSeconds}.{payload}";
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(signedPayload);
        var hash = HMACSHA256.HashData(keyBytes, payloadBytes);
        return SignaturePrefix + Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool Verify(
        string secret,
        long unixTimestampSeconds,
        string payload,
        string? signatureHeader,
        TimeSpan? tolerance = null,
        DateTimeOffset? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signatureHeader) || payload is null)
        {
            return false;
        }

        if (tolerance is { } window && utcNow is { } now)
        {
            DateTimeOffset timestamp;
            try
            {
                timestamp = DateTimeOffset.FromUnixTimeSeconds(unixTimestampSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }

            var delta = (now - timestamp).Duration();
            if (delta > window)
            {
                return false;
            }
        }

        var expected = Sign(secret, unixTimestampSeconds, payload);
        return FixedTimeEquals(expected, signatureHeader);
    }

    public static bool FixedTimeEquals(string expected, string actual)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);

        if (expectedBytes.Length != actualBytes.Length)
        {
            // Compare against expected to keep a constant-time path even on length mismatch.
            CryptographicOperations.FixedTimeEquals(expectedBytes, expectedBytes);
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    public static string GenerateSecret(int byteLength = 32)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
