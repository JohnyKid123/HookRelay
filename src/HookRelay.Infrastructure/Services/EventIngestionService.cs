using HookRelay.Core.Abstractions;
using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Core.Matching;
using HookRelay.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HookRelay.Infrastructure.Services;

/// <summary>
/// Transactional outbox ingestion: persist the event and matching delivery rows atomically.
/// </summary>
public sealed class EventIngestionService
{
    private readonly HookRelayDbContext _db;
    private readonly IClock _clock;
    private readonly ILogger<EventIngestionService> _logger;

    public EventIngestionService(HookRelayDbContext db, IClock clock, ILogger<EventIngestionService> logger)
    {
        _db = db;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IngestEventResult> IngestAsync(IngestEventCommand command, CancellationToken cancellationToken)
    {
        var idempotencyKey = string.IsNullOrWhiteSpace(command.IdempotencyKey) ? null : command.IdempotencyKey.Trim();

        if (idempotencyKey is not null)
        {
            var existing = await FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            if (idempotencyKey is not null)
            {
                var raced = await FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
                if (raced is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return raced;
                }
            }

            var now = _clock.UtcNow;
            var webhookEvent = new WebhookEvent
            {
                Id = Guid.NewGuid(),
                EventType = command.EventType.Trim(),
                PayloadJson = command.PayloadJson,
                IdempotencyKey = idempotencyKey,
                CreatedAt = now
            };

            _db.Events.Add(webhookEvent);

            var subscriptions = await _db.Subscriptions
                .Where(s => s.IsActive)
                .ToListAsync(cancellationToken);

            var deliveryCount = 0;
            foreach (var subscription in subscriptions)
            {
                if (!EventTypeMatcher.IsMatchAny(webhookEvent.EventType, subscription.EventTypes))
                {
                    continue;
                }

                _db.Deliveries.Add(new Delivery
                {
                    Id = Guid.NewGuid(),
                    EventId = webhookEvent.Id,
                    SubscriptionId = subscription.Id,
                    Status = DeliveryStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                deliveryCount++;
            }

            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Ingested event {EventId} type {EventType} with {DeliveryCount} outbox deliveries",
                webhookEvent.Id, webhookEvent.EventType, deliveryCount);

            return new IngestEventResult(webhookEvent, Created: true, deliveryCount);
        }
        catch (DbUpdateException) when (idempotencyKey is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            _db.ChangeTracker.Clear();
            var existing = await FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            throw;
        }
    }

    public async Task<WebhookEvent?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _db.Events
            .AsNoTracking()
            .Include(e => e.Deliveries)
            .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
    }

    private async Task<IngestEventResult?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        var existing = await _db.Events
            .AsNoTracking()
            .Include(e => e.Deliveries)
            .FirstOrDefaultAsync(e => e.IdempotencyKey == idempotencyKey, cancellationToken);

        return existing is null
            ? null
            : new IngestEventResult(existing, Created: false, existing.Deliveries.Count);
    }
}
