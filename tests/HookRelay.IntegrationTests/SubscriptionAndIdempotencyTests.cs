using System.Net;
using System.Net.Http.Json;
using HookRelay.Api.Contracts;
using HookRelay.IntegrationTests.Infrastructure;

namespace HookRelay.IntegrationTests;

public sealed class SubscriptionAndIdempotencyTests : IAsyncLifetime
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
    public async Task SubscriptionCrud_AndSecretRotation_WorkEndToEnd()
    {
        var created = await _client.CreateSubscriptionAsync(_receiver.Url, ["order.created", "order.*"]);
        Assert.Equal(_receiver.Url, created.TargetUrl);
        Assert.False(string.IsNullOrWhiteSpace(created.Secret));
        Assert.Contains("order.*", created.EventTypes);

        var listResponse = await _client.GetAsync("/api/subscriptions");
        listResponse.EnsureSuccessStatusCode();
        var list = await listResponse.Content.ReadFromJsonAsync<List<SubscriptionResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(list);
        Assert.Contains(list, s => s.Id == created.Id);

        var getResponse = await _client.GetAsync($"/api/subscriptions/{created.Id}");
        getResponse.EnsureSuccessStatusCode();
        var fetched = await getResponse.Content.ReadFromJsonAsync<SubscriptionResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);

        var patchResponse = await _client.PatchAsJsonAsync($"/api/subscriptions/{created.Id}", new
        {
            timeoutSeconds = 8,
            eventTypes = new[] { "payment.*" }
        });
        patchResponse.EnsureSuccessStatusCode();
        var patched = await patchResponse.Content.ReadFromJsonAsync<SubscriptionResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(patched);
        Assert.Equal(8, patched.TimeoutSeconds);
        Assert.Equal(["payment.*"], patched.EventTypes);

        var originalSecret = patched.Secret;
        var rotateResponse = await _client.PostAsync($"/api/subscriptions/{created.Id}/rotate-secret", content: null);
        rotateResponse.EnsureSuccessStatusCode();
        var rotated = await rotateResponse.Content.ReadFromJsonAsync<SubscriptionResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(rotated);
        Assert.NotEqual(originalSecret, rotated.Secret);
        Assert.Equal(64, rotated.Secret.Length);

        var deleteResponse = await _client.DeleteAsync($"/api/subscriptions/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var missing = await _client.GetAsync($"/api/subscriptions/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task EventIngestion_WithIdempotencyKey_DoesNotDuplicateDeliveries()
    {
        await _client.CreateSubscriptionAsync(_receiver.Url, ["order.created"]);

        var first = await _client.IngestAsync("order.created", new { orderId = "ord_1" }, "idem-123");
        Assert.True(first.Created);
        Assert.Equal(1, first.DeliveryCount);

        var secondResponse = await SendIngestAsync("order.created", new { orderId = "ord_1" }, "idem-123");
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var second = await secondResponse.Content.ReadFromJsonAsync<IngestEventResponse>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(second);
        Assert.False(second.Created);
        Assert.Equal(first.Id, second.Id);

        var deliveriesResponse = await _client.GetAsync($"/api/deliveries?eventId={first.Id}");
        deliveriesResponse.EnsureSuccessStatusCode();
        var page = await deliveriesResponse.Content.ReadFromJsonAsync<PagedResponse<DeliverySummaryResponse>>(ApiClientExtensions.JsonOptions);
        Assert.NotNull(page);
        Assert.Equal(1, page.TotalCount);
    }

    [Fact]
    public async Task CreateSubscription_WithInvalidUrl_ReturnsProblemDetails()
    {
        var response = await _client.PostAsJsonAsync("/api/subscriptions", new
        {
            targetUrl = "not-a-url",
            eventTypes = new[] { "order.created" }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("TargetUrl", body, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<HttpResponseMessage> SendIngestAsync(string eventType, object payload, string idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/events")
        {
            Content = JsonContent.Create(new { eventType, payload })
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        return await _client.SendAsync(request);
    }
}
