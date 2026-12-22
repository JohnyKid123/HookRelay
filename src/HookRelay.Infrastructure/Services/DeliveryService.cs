using HookRelay.Core.Abstractions;
using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HookRelay.Infrastructure.Services;

public sealed class DeliveryService
{
    private readonly HookRelayDbContext _db;
    private readonly IClock _clock;

    public DeliveryService(HookRelayDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<PagedResult<Delivery>> QueryAsync(DeliveryQuery query, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var source = _db.Deliveries.AsNoTracking().AsQueryable();
        if (query.Status is { } status)
        {
            source = source.Where(d => d.Status == status);
        }

        if (query.SubscriptionId is { } subscriptionId)
        {
            source = source.Where(d => d.SubscriptionId == subscriptionId);
        }

        if (query.EventId is { } eventId)
        {
            source = source.Where(d => d.EventId == eventId);
        }

        var total = await source.CountAsync(cancellationToken);
        var items = await source
            .OrderByDescending(d => d.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Delivery>(items, page, pageSize, total);
    }

    public Task<Delivery?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        _db.Deliveries.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<DeliveryAttempt>?> GetAttemptsAsync(Guid deliveryId, CancellationToken cancellationToken)
    {
        var exists = await _db.Deliveries.AsNoTracking().AnyAsync(d => d.Id == deliveryId, cancellationToken);
        if (!exists)
        {
            return null;
        }

        return await _db.DeliveryAttempts
            .AsNoTracking()
            .Where(a => a.DeliveryId == deliveryId)
            .OrderBy(a => a.AttemptNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<Delivery?> ReplayAsync(Guid id, CancellationToken cancellationToken)
    {
        var delivery = await _db.Deliveries.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (delivery is null)
        {
            return null;
        }

        if (delivery.Status is not (DeliveryStatus.DeadLettered or DeliveryStatus.Retrying))
        {
            throw new InvalidOperationException($"Delivery {id} cannot be replayed from status {delivery.Status}.");
        }

        Requeue(delivery, _clock.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);
        return delivery;
    }

    public async Task<int> ReplayDeadLettersAsync(Guid? subscriptionId, CancellationToken cancellationToken)
    {
        var query = _db.Deliveries.Where(d => d.Status == DeliveryStatus.DeadLettered);
        if (subscriptionId is { } id)
        {
            query = query.Where(d => d.SubscriptionId == id);
        }

        var deliveries = await query.ToListAsync(cancellationToken);
        var now = _clock.UtcNow;
        foreach (var delivery in deliveries)
        {
            Requeue(delivery, now);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return deliveries.Count;
    }

    private static void Requeue(Delivery delivery, DateTimeOffset now)
    {
        delivery.Status = DeliveryStatus.Pending;
        delivery.AttemptCount = 0;
        delivery.NextAttemptAt = now;
        delivery.LastError = null;
        delivery.UpdatedAt = now;
        delivery.DeliveredAt = null;
    }
}
