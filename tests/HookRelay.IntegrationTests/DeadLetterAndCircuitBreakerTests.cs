using System.Net;
using System.Net.Http.Json;
using HookRelay.Api.Contracts;
using HookRelay.Core.Enums;
using HookRelay.IntegrationTests.Infrastructure;

namespace HookRelay.IntegrationTests;

public sealed class DeadLetterAndCircuitBreakerTests : IAsyncLifetime
{
    private HookRelayApiFactory? _factory;
    private readonly MockWebhookReceiver _receiver = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _receiver.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _receiver.DisposeAsync();
    }

    [Fact]
    public async Task ExhaustedAttempts_DeadLetter_ThenReplaySucceeds()
    {
        _factory = new HookRelayApiFactory();
        _client = _factory.CreateClient();
        _receiver.StatusFactory = _ => 500;

        await _client.CreateSubscriptionAsync(_receiver.Url, ["shipment.failed"], maxAttempts: 2);
        var ingested = await _client.IngestAsync("shipment.failed", new { shipmentId = "shp_1" });

        var deadLettered = await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.DeadLettered, TimeSpan.FromSeconds(20));
        Assert.Equal(2, deadLettered.AttemptCount);

        var attemptsResponse = await _client.GetAsync($"/api/deliveries/{deadLettered.Id}/attempts");
        var attempts = await attemptsResponse.Content.ReadFromJsonAsync<List<AttemptResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(attempts);
        Assert.Equal(2, attempts.Count);
        Assert.All(attempts, a => Assert.False(a.Success));

        _receiver.StatusFactory = _ => 200;
        var replayResponse = await _client.PostAsync($"/api/deliveries/{deadLettered.Id}/replay", content: null);
        replayResponse.EnsureSuccessStatusCode();

        var delivered = await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.Delivered, TimeSpan.FromSeconds(15));
        Assert.Equal(DeliveryStatus.Delivered, delivered.Status);

        var afterReplay = await _client.GetAsync($"/api/deliveries/{deadLettered.Id}/attempts");
        var allAttempts = await afterReplay.Content.ReadFromJsonAsync<List<AttemptResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(allAttempts);
        Assert.True(allAttempts.Count >= 3);
        Assert.Contains(allAttempts, a => a.Success);
    }

    [Fact]
    public async Task CircuitBreaker_OpensAfterConsecutiveFailures_AndRecoversAfterCooldown()
    {
        _factory = new HookRelayApiFactory(new Dictionary<string, string?>
        {
            ["Delivery:CircuitBreakerFailureThreshold"] = "3",
            ["Delivery:CircuitBreakerCooldownSeconds"] = "2",
            ["Delivery:BaseDelayMs"] = "50",
            ["Delivery:MaxDelayMs"] = "80",
            ["Delivery:JitterFactor"] = "0"
        });
        _client = _factory.CreateClient();
        _receiver.StatusFactory = _ => 500;

        await _client.CreateSubscriptionAsync(_receiver.Url, ["billing.failed"], maxAttempts: 12);
        var ingested = await _client.IngestAsync("billing.failed", new { invoiceId = "inv_cb" });

        await ApiClientExtensions.WaitUntilAsync(
            () => Task.FromResult(_receiver.RequestCount >= 3),
            TimeSpan.FromSeconds(15),
            "Expected the endpoint to receive three failing deliveries before the circuit opened.");

        var countAfterTrip = _receiver.RequestCount;
        await Task.Delay(700);
        Assert.Equal(countAfterTrip, _receiver.RequestCount);

        _receiver.StatusFactory = _ => 200;
        var delivered = await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.Delivered, TimeSpan.FromSeconds(20));
        Assert.Equal(DeliveryStatus.Delivered, delivered.Status);
        Assert.True(_receiver.RequestCount > countAfterTrip);
    }
}
