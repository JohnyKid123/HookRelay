using System.Net.Http.Json;
using HookRelay.Api.Contracts;
using HookRelay.Core.Enums;
using HookRelay.IntegrationTests.Infrastructure;

namespace HookRelay.IntegrationTests;

public sealed class HealthAndMetricsTests : IAsyncLifetime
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
    public async Task Health_ReturnsHealthyWhenDatabaseIsReachable()
    {
        var response = await _client.GetAsync("/health");
        response.EnsureSuccessStatusCode();
        var health = await response.Content.ReadFromJsonAsync<HealthResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(health);
        Assert.Equal("Healthy", health.Status);
        Assert.Equal("up", health.Database);
    }

    [Fact]
    public async Task Metrics_ReflectIngestedAndDeliveredCounts()
    {
        var beforeResponse = await _client.GetAsync("/metrics");
        beforeResponse.EnsureSuccessStatusCode();
        var before = await beforeResponse.Content.ReadFromJsonAsync<MetricsResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(before);

        await _client.CreateSubscriptionAsync(_receiver.Url, ["metrics.ping"]);
        var ingested = await _client.IngestAsync("metrics.ping", new { ok = true });
        await _client.WaitForDeliveryStatusAsync(ingested.Id, DeliveryStatus.Delivered);

        var afterResponse = await _client.GetAsync("/metrics");
        afterResponse.EnsureSuccessStatusCode();
        var after = await afterResponse.Content.ReadFromJsonAsync<MetricsResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(after);
        Assert.Equal(before.TotalEvents + 1, after.TotalEvents);
        Assert.True(after.Delivered >= before.Delivered + 1);
        Assert.True(after.TotalSubscriptions >= 1);
        Assert.True(after.SuccessRate > 0);
        Assert.True(after.AverageLatencyMs >= 0);

        using var prometheusRequest = new HttpRequestMessage(HttpMethod.Get, "/metrics");
        prometheusRequest.Headers.TryAddWithoutValidation("Accept", "text/plain");
        var prometheusResponse = await _client.SendAsync(prometheusRequest);
        prometheusResponse.EnsureSuccessStatusCode();
        Assert.Equal("text/plain", prometheusResponse.Content.Headers.ContentType?.MediaType);
        var text = await prometheusResponse.Content.ReadAsStringAsync();
        Assert.Contains("hookrelay_events_total", text, StringComparison.Ordinal);
        Assert.Contains("hookrelay_deliveries_delivered", text, StringComparison.Ordinal);
    }
}
