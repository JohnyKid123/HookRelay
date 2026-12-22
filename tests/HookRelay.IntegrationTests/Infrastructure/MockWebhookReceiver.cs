using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HookRelay.IntegrationTests.Infrastructure;

public sealed record ReceivedWebhook(
    string Body,
    string? Signature,
    string? Timestamp,
    string? DeliveryId,
    string? EventId,
    string? EventType,
    IReadOnlyDictionary<string, string> Headers,
    DateTimeOffset ReceivedAt);

public sealed class MockWebhookReceiver : IAsyncDisposable
{
    private readonly ConcurrentQueue<ReceivedWebhook> _received = new();
    private WebApplication? _app;
    private int _requestCount;

    public string Url { get; private set; } = string.Empty;

    public int RequestCount => Volatile.Read(ref _requestCount);

    public IReadOnlyList<ReceivedWebhook> Received => _received.ToArray();

    public Func<ReceivedWebhook, int> StatusFactory { get; set; } = _ => StatusCodes.Status200OK;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting();

        _app = builder.Build();
        _app.MapPost("/hooks", HandleAsync);
        await _app.StartAsync();

        var address = _app.Urls.Single();
        Url = address.TrimEnd('/') + "/hooks";
    }

    public void Reset()
    {
        while (_received.TryDequeue(out _))
        {
        }

        Interlocked.Exchange(ref _requestCount, 0);
        StatusFactory = _ => StatusCodes.Status200OK;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null)
        {
            return;
        }

        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    private async Task HandleAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        var headers = context.Request.Headers.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        var received = new ReceivedWebhook(
            body,
            context.Request.Headers["X-HookRelay-Signature"].FirstOrDefault(),
            context.Request.Headers["X-HookRelay-Timestamp"].FirstOrDefault(),
            context.Request.Headers["X-HookRelay-Delivery-Id"].FirstOrDefault(),
            context.Request.Headers["X-HookRelay-Event-Id"].FirstOrDefault(),
            context.Request.Headers["X-HookRelay-Event-Type"].FirstOrDefault(),
            headers,
            DateTimeOffset.UtcNow);

        _received.Enqueue(received);
        Interlocked.Increment(ref _requestCount);

        var status = StatusFactory(received);
        context.Response.StatusCode = status;
        await context.Response.WriteAsync(status is >= 200 and <= 299 ? "ok" : "temporary failure");
    }
}
