using HookRelay.Core.Enums;
using HookRelay.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HookRelay.Infrastructure.Services;

public sealed class MetricsService
{
    private readonly HookRelayDbContext _db;

    public MetricsService(HookRelayDbContext db)
    {
        _db = db;
    }

    public async Task<MetricsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        var totalEvents = await _db.Events.LongCountAsync(cancellationToken);
        var totalDeliveries = await _db.Deliveries.LongCountAsync(cancellationToken);
        var pending = await _db.Deliveries.LongCountAsync(d => d.Status == DeliveryStatus.Pending, cancellationToken);
        var inFlight = await _db.Deliveries.LongCountAsync(d => d.Status == DeliveryStatus.InFlight, cancellationToken);
        var retrying = await _db.Deliveries.LongCountAsync(d => d.Status == DeliveryStatus.Retrying, cancellationToken);
        var delivered = await _db.Deliveries.LongCountAsync(d => d.Status == DeliveryStatus.Delivered, cancellationToken);
        var deadLettered = await _db.Deliveries.LongCountAsync(d => d.Status == DeliveryStatus.DeadLettered, cancellationToken);
        var totalSubscriptions = await _db.Subscriptions.LongCountAsync(cancellationToken);
        var activeSubscriptions = await _db.Subscriptions.LongCountAsync(s => s.IsActive, cancellationToken);

        var successfulLatencies = await _db.DeliveryAttempts
            .Where(a => a.Success)
            .Select(a => a.LatencyMs)
            .ToListAsync(cancellationToken);

        var averageLatency = successfulLatencies.Count == 0 ? 0 : successfulLatencies.Average();
        var terminal = delivered + deadLettered;
        var successRate = terminal == 0 ? 0 : (double)delivered / terminal;

        return new MetricsSnapshot(
            totalEvents,
            totalDeliveries,
            pending,
            inFlight,
            retrying,
            delivered,
            deadLettered,
            totalSubscriptions,
            activeSubscriptions,
            averageLatency,
            successRate);
    }

    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken) =>
        await _db.Database.CanConnectAsync(cancellationToken);
}
