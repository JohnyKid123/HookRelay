using System.Net;
using System.Net.Http.Json;
using HookRelay.Api.Contracts;
using HookRelay.Core.Enums;
using HookRelay.Core.Security;
using HookRelay.IntegrationTests.Infrastructure;

namespace HookRelay.IntegrationTests;

public sealed class DeliveryPipelineTests : IAsyncLifetime
{
    private readonly HookRelayApiFactory _factory = new();
    private readonly MockWebhookReceiver _receiver = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _receiver.StartAsync();
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _receiver.DisposeAsync();
    }

    [Fact]
    public async Task EndToEndDelivery_SignsPayloadAndMarksDelivered()
    {
        const string secret = "consumer-shared-secret";
        var subscription = await _client.CreateSubscriptionAsync(_receiver.Url, ["order.created"], secret);
        var ingested = await _client.IngestAsync("order.created", new { orderId = "ord_42", total = 19.5 });

        var delivery = await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.Delivered);
        Assert.Equal(DeliveryStatus.Delivered, delivery.Status);
        Assert.True(delivery.AttemptCount >= 1);

        await ApiClientExtensions.WaitUntilAsync(() => Task.FromResult(_receiver.RequestCount >= 1));
        var received = Assert.Single(_receiver.Received);
        Assert.Equal(ingested.Id.ToString(), received.EventId);
        Assert.Equal("order.created", received.EventType);
        Assert.Equal(delivery.Id.ToString(), received.DeliveryId);
        Assert.False(string.IsNullOrWhiteSpace(received.Signature));
        Assert.True(long.TryParse(received.Timestamp, out var timestamp));
        Assert.True(HmacSigner.Verify(subscription.Secret, timestamp, received.Body, received.Signature));
        Assert.Contains("ord_42", received.Body, StringComparison.Ordinal);

        var attemptsResponse = await _client.GetAsync($"/api/deliveries/{delivery.Id}/attempts");
        attemptsResponse.EnsureSuccessStatusCode();
        var attempts = await attemptsResponse.Content.ReadFromJsonAsync<List<AttemptResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(attempts);
        Assert.Contains(attempts, a => a.Success && a.HttpStatus == 200);
    }

    [Fact]
    public async Task TransientFailure_RetriesAndEventuallyDelivers()
    {
        var failuresRemaining = 2;
        _receiver.StatusFactory = _ =>
        {
            if (Interlocked.Decrement(ref failuresRemaining) >= 0)
            {
                return 500;
            }

            return 200;
        };

        await _client.CreateSubscriptionAsync(_receiver.Url, ["invoice.paid"], maxAttempts: 5);
        var ingested = await _client.IngestAsync("invoice.paid", new { invoiceId = "inv_9" });

        var delivery = await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.Delivered, TimeSpan.FromSeconds(20));
        Assert.True(delivery.AttemptCount >= 3);

        var attemptsResponse = await _client.GetAsync($"/api/deliveries/{delivery.Id}/attempts");
        var attempts = await attemptsResponse.Content.ReadFromJsonAsync<List<AttemptResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(attempts);
        Assert.True(attempts.Count >= 3);
        Assert.Contains(attempts, a => !a.Success && a.HttpStatus == 500);
        Assert.Contains(attempts, a => a.Success && a.HttpStatus == 200);
        Assert.Equal(attempts.Count, attempts.Select(a => a.AttemptNumber).Distinct().Count());
    }
}
