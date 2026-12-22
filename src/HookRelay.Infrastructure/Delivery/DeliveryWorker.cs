using System.Threading.Channels;
using HookRelay.Core.Abstractions;
using HookRelay.Core.Delivery;
using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Core.Resilience;
using HookRelay.Infrastructure.Http;
using HookRelay.Infrastructure.Options;
using HookRelay.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HookRelay.Infrastructure.Workers;

/// <summary>
/// Background delivery engine: polls the transactional outbox, fans work into a bounded
/// channel, and processes deliveries with a fixed worker pool.
/// </summary>
public sealed class DeliveryWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DeliveryOptions _options;
    private readonly IClock _clock;
    private readonly ILogger<DeliveryWorker> _logger;

    public DeliveryWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<DeliveryOptions> options,
        IClock clock,
        ILogger<DeliveryWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverStaleInFlightAsync(stoppingToken);

        var capacity = Math.Max(_options.ChannelCapacity, _options.WorkerCount);
        var channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = true
        });

        var workerCount = Math.Max(1, _options.WorkerCount);
        var consumers = Enumerable.Range(0, workerCount)
            .Select(workerId => ConsumeAsync(workerId, channel.Reader, stoppingToken))
            .ToArray();

        var producer = ProduceAsync(channel.Writer, stoppingToken);

        try
        {
            await Task.WhenAll(consumers.Append(producer));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // graceful shutdown
        }
    }

    private async Task ProduceAsync(ChannelWriter<Guid> writer, CancellationToken stoppingToken)
    {
        var pollInterval = TimeSpan.FromMilliseconds(Math.Max(25, _options.PollIntervalMs));

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var claimed = await ClaimDueDeliveriesAsync(stoppingToken);
                    foreach (var deliveryId in claimed)
                    {
                        await writer.WriteAsync(deliveryId, stoppingToken);
                    }

                    if (claimed.Count == 0)
                    {
                        await Task.Delay(pollInterval, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Delivery producer loop failed");
                    await Task.Delay(pollInterval, stoppingToken);
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task ConsumeAsync(int workerId, ChannelReader<Guid> reader, CancellationToken stoppingToken)
    {
        await foreach (var deliveryId in reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await ProcessDeliveryAsync(deliveryId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Worker {WorkerId} failed processing delivery {DeliveryId}", workerId, deliveryId);
                await TryReleaseAsync(deliveryId, stoppingToken);
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> ClaimDueDeliveriesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HookRelayDbContext>();
        var now = _clock.UtcNow;
        var batchSize = Math.Max(1, _options.BatchSize);

        var candidateIds = await db.Deliveries
            .AsNoTracking()
            .Where(d => (d.Status == DeliveryStatus.Pending || d.Status == DeliveryStatus.Retrying)
                        && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Select(d => d.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var claimed = new List<Guid>(candidateIds.Count);
        foreach (var id in candidateIds)
        {
            var updated = await db.Deliveries
                .Where(d => d.Id == id
                            && (d.Status == DeliveryStatus.Pending || d.Status == DeliveryStatus.Retrying)
                            && d.NextAttemptAt <= now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(d => d.Status, DeliveryStatus.InFlight)
                    .SetProperty(d => d.UpdatedAt, now), cancellationToken);

            if (updated == 1)
            {
                claimed.Add(id);
            }
        }

        return claimed;
    }

    private async Task ProcessDeliveryAsync(Guid deliveryId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HookRelayDbContext>();
        var http = scope.ServiceProvider.GetRequiredService<WebhookHttpClient>();
        var backoff = scope.ServiceProvider.GetRequiredService<BackoffCalculator>();
        var deliveryOptions = scope.ServiceProvider.GetRequiredService<IOptions<DeliveryOptions>>().Value;

        var delivery = await db.Deliveries.FirstOrDefaultAsync(d => d.Id == deliveryId, cancellationToken);
        if (delivery is null || delivery.Status != DeliveryStatus.InFlight)
        {
            return;
        }

        var subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == delivery.SubscriptionId, cancellationToken);
        var webhookEvent = await db.Events.FirstOrDefaultAsync(e => e.Id == delivery.EventId, cancellationToken);
        var now = _clock.UtcNow;

        if (subscription is null || webhookEvent is null || !subscription.IsActive)
        {
            delivery.Status = DeliveryStatus.DeadLettered;
            delivery.LastError = subscription is null
                ? "Subscription no longer exists."
                : webhookEvent is null
                    ? "Event no longer exists."
                    : "Subscription is inactive.";
            delivery.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var circuit = await db.Circuits.FirstOrDefaultAsync(c => c.SubscriptionId == subscription.Id, cancellationToken);
        if (circuit is null)
        {
            circuit = new EndpointCircuit
            {
                SubscriptionId = subscription.Id,
                State = CircuitState.Closed,
                UpdatedAt = now
            };
            db.Circuits.Add(circuit);
        }

        var breakerOptions = new CircuitBreakerOptions
        {
            FailureThreshold = Math.Max(1, deliveryOptions.CircuitBreakerFailureThreshold),
            Cooldown = TimeSpan.FromSeconds(Math.Max(1, deliveryOptions.CircuitBreakerCooldownSeconds))
        };

        var decision = CircuitBreaker.Evaluate(circuit, now, breakerOptions);
        if (!decision.AllowRequest)
        {
            delivery.Status = DeliveryStatus.Retrying;
            delivery.NextAttemptAt = decision.RetryAt ?? now.Add(breakerOptions.Cooldown);
            delivery.LastError = "Circuit breaker open.";
            delivery.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            _logger.LogInformation(
                "Skipping delivery {DeliveryId}; circuit open for subscription {SubscriptionId} until {RetryAt}",
                delivery.Id, subscription.Id, delivery.NextAttemptAt);
            return;
        }

        var result = await http.DeliverAsync(subscription, webhookEvent, delivery, cancellationToken);
        now = _clock.UtcNow;
        delivery.AttemptCount++;
        delivery.LastHttpStatus = result.HttpStatus;
        delivery.LastLatencyMs = result.LatencyMs;
        delivery.LastError = result.Success ? null : result.ErrorSnippet;
        delivery.UpdatedAt = now;

        var previousAttempts = await db.DeliveryAttempts
            .Where(a => a.DeliveryId == delivery.Id)
            .Select(a => a.AttemptNumber)
            .ToListAsync(cancellationToken);
        var attemptNumber = previousAttempts.Count == 0 ? 1 : previousAttempts.Max() + 1;

        db.DeliveryAttempts.Add(new DeliveryAttempt
        {
            Id = Guid.NewGuid(),
            DeliveryId = delivery.Id,
            AttemptNumber = attemptNumber,
            HttpStatus = result.HttpStatus,
            LatencyMs = result.LatencyMs,
            ErrorSnippet = result.ErrorSnippet,
            Success = result.Success,
            AttemptedAt = now
        });

        if (result.Success)
        {
            CircuitBreaker.RecordSuccess(circuit, now);
            delivery.Status = DeliveryStatus.Delivered;
            delivery.DeliveredAt = now;
            delivery.NextAttemptAt = now;
            _logger.LogInformation(
                "Delivered {DeliveryId} to subscription {SubscriptionId} in {LatencyMs}ms",
                delivery.Id, subscription.Id, result.LatencyMs);
        }
        else
        {
            CircuitBreaker.RecordFailure(circuit, now, breakerOptions);

            if (delivery.AttemptCount >= subscription.MaxAttempts)
            {
                delivery.Status = DeliveryStatus.DeadLettered;
                _logger.LogWarning(
                    "Delivery {DeliveryId} dead-lettered after {AttemptCount} attempts",
                    delivery.Id, delivery.AttemptCount);
            }
            else
            {
                var delay = backoff.ComputeDelay(delivery.AttemptCount);
                delivery.Status = DeliveryStatus.Retrying;
                delivery.NextAttemptAt = now.Add(delay);
                _logger.LogInformation(
                    "Delivery {DeliveryId} failed; retrying at {NextAttemptAt} (attempt {AttemptCount})",
                    delivery.Id, delivery.NextAttemptAt, delivery.AttemptCount);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task RecoverStaleInFlightAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HookRelayDbContext>();
        var now = _clock.UtcNow;
        var recovered = await db.Deliveries
            .Where(d => d.Status == DeliveryStatus.InFlight)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, DeliveryStatus.Retrying)
                .SetProperty(d => d.NextAttemptAt, now)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (recovered > 0)
        {
            _logger.LogWarning("Recovered {Count} in-flight deliveries after worker start", recovered);
        }
    }

    private async Task TryReleaseAsync(Guid deliveryId, CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HookRelayDbContext>();
            var now = _clock.UtcNow;
            await db.Deliveries
                .Where(d => d.Id == deliveryId && d.Status == DeliveryStatus.InFlight)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(d => d.Status, DeliveryStatus.Retrying)
                    .SetProperty(d => d.NextAttemptAt, now)
                    .SetProperty(d => d.UpdatedAt, now), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to release delivery {DeliveryId} back to retrying", deliveryId);
        }
    }
}
