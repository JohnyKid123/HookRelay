using HookRelay.Core.Abstractions;
using HookRelay.Core.Entities;
using HookRelay.Core.Enums;
using HookRelay.Core.Security;
using HookRelay.Infrastructure.Options;
using HookRelay.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HookRelay.Infrastructure.Services;

public sealed class SubscriptionService
{
    private readonly HookRelayDbContext _db;
    private readonly IClock _clock;
    private readonly DeliveryOptions _options;

    public SubscriptionService(HookRelayDbContext db, IClock clock, IOptions<DeliveryOptions> options)
    {
        _db = db;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<Subscription> CreateAsync(CreateSubscriptionCommand command, CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var subscription = new Subscription
        {
            Id = Guid.NewGuid(),
            TargetUrl = command.TargetUrl.Trim(),
            EventTypes = command.EventTypes.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
            Secret = string.IsNullOrWhiteSpace(command.Secret) ? HmacSigner.GenerateSecret() : command.Secret.Trim(),
            MaxAttempts = command.MaxAttempts ?? _options.DefaultMaxAttempts,
            TimeoutSeconds = command.TimeoutSeconds ?? _options.DefaultTimeoutSeconds,
            CustomHeaders = command.CustomHeaders is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(command.CustomHeaders, StringComparer.OrdinalIgnoreCase),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
            Circuit = new EndpointCircuit
            {
                State = CircuitState.Closed,
                ConsecutiveFailures = 0,
                UpdatedAt = now
            }
        };
        subscription.Circuit.SubscriptionId = subscription.Id;

        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync(cancellationToken);
        return subscription;
    }

    public Task<List<Subscription>> ListAsync(CancellationToken cancellationToken) =>
        _db.Subscriptions.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);

    public Task<Subscription?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<Subscription?> UpdateAsync(Guid id, UpdateSubscriptionCommand command, CancellationToken cancellationToken)
    {
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (subscription is null)
        {
            return null;
        }

        if (command.TargetUrl is not null)
        {
            subscription.TargetUrl = command.TargetUrl.Trim();
        }

        if (command.EventTypes is not null)
        {
            subscription.EventTypes = command.EventTypes.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        }

        if (command.MaxAttempts is not null)
        {
            subscription.MaxAttempts = command.MaxAttempts.Value;
        }

        if (command.TimeoutSeconds is not null)
        {
            subscription.TimeoutSeconds = command.TimeoutSeconds.Value;
        }

        if (command.CustomHeaders is not null)
        {
            subscription.CustomHeaders = new Dictionary<string, string>(command.CustomHeaders, StringComparer.OrdinalIgnoreCase);
        }

        if (command.IsActive is not null)
        {
            subscription.IsActive = command.IsActive.Value;
        }

        subscription.UpdatedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return subscription;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (subscription is null)
        {
            return false;
        }

        _db.Subscriptions.Remove(subscription);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Subscription?> RotateSecretAsync(Guid id, CancellationToken cancellationToken)
    {
        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (subscription is null)
        {
            return null;
        }

        subscription.Secret = HmacSigner.GenerateSecret();
        subscription.UpdatedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return subscription;
    }
}
