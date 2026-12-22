using System.Text.Json;
using HookRelay.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HookRelay.Infrastructure.Persistence;

public sealed class HookRelayDbContext : DbContext
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public HookRelayDbContext(DbContextOptions<HookRelayDbContext> options)
        : base(options)
    {
    }

    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<WebhookEvent> Events => Set<WebhookEvent>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryAttempt> DeliveryAttempts => Set<DeliveryAttempt>();
    public DbSet<EndpointCircuit> Circuits => Set<EndpointCircuit>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite cannot translate DateTimeOffset comparisons; persist UTC ticks instead.
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<DateTimeOffsetToUtcTicksConverter>();
        configurationBuilder.Properties<DateTimeOffset?>()
            .HaveConversion<NullableDateTimeOffsetToUtcTicksConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var eventTypesConverter = new ValueConverter<List<string>, string>(
            v => JsonSerializer.Serialize(v, JsonOptions),
            v => JsonSerializer.Deserialize<List<string>>(v, JsonOptions) ?? new List<string>());

        var eventTypesComparer = new ValueComparer<List<string>>(
            (a, b) => (a ?? new List<string>()).SequenceEqual(b ?? new List<string>()),
            v => v.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode(StringComparison.Ordinal))),
            v => v.ToList());

        var headersConverter = new ValueConverter<Dictionary<string, string>, string>(
            v => JsonSerializer.Serialize(v, JsonOptions),
            v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, JsonOptions)
                 ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var headersComparer = new ValueComparer<Dictionary<string, string>>(
            (a, b) => DictionariesEqual(a, b),
            v => v.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key.GetHashCode(StringComparison.OrdinalIgnoreCase), pair.Value.GetHashCode(StringComparison.Ordinal))),
            v => new Dictionary<string, string>(v, StringComparer.OrdinalIgnoreCase));

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.ToTable("subscriptions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TargetUrl).HasMaxLength(2048).IsRequired();
            entity.Property(x => x.Secret).HasMaxLength(256).IsRequired();
            entity.Property(x => x.EventTypes)
                .HasConversion(eventTypesConverter)
                .Metadata.SetValueComparer(eventTypesComparer);
            entity.Property(x => x.CustomHeaders)
                .HasConversion(headersConverter)
                .Metadata.SetValueComparer(headersComparer);
            entity.HasIndex(x => x.IsActive);
            entity.HasMany(x => x.Deliveries)
                .WithOne(x => x.Subscription)
                .HasForeignKey(x => x.SubscriptionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Circuit)
                .WithOne(x => x.Subscription)
                .HasForeignKey<EndpointCircuit>(x => x.SubscriptionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebhookEvent>(entity =>
        {
            entity.ToTable("events");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.EventType).HasMaxLength(256).IsRequired();
            entity.Property(x => x.PayloadJson).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(256);
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => x.CreatedAt);
            entity.HasMany(x => x.Deliveries)
                .WithOne(x => x.Event)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Delivery>(entity =>
        {
            entity.ToTable("deliveries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.LastError).HasMaxLength(1024);
            entity.HasIndex(x => new { x.Status, x.NextAttemptAt });
            entity.HasIndex(x => x.SubscriptionId);
            entity.HasIndex(x => x.EventId);
            entity.HasMany(x => x.Attempts)
                .WithOne(x => x.Delivery)
                .HasForeignKey(x => x.DeliveryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeliveryAttempt>(entity =>
        {
            entity.ToTable("delivery_attempts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ErrorSnippet).HasMaxLength(1024);
            entity.HasIndex(x => new { x.DeliveryId, x.AttemptNumber });
        });

        modelBuilder.Entity<EndpointCircuit>(entity =>
        {
            entity.ToTable("endpoint_circuits");
            entity.HasKey(x => x.SubscriptionId);
            entity.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
        });
    }

    private static bool DictionariesEqual(Dictionary<string, string>? left, Dictionary<string, string>? right)
    {
        left ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        right ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value) || !string.Equals(pair.Value, value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class DateTimeOffsetToUtcTicksConverter : ValueConverter<DateTimeOffset, long>
    {
        public DateTimeOffsetToUtcTicksConverter()
            : base(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero))
        {
        }
    }

    private sealed class NullableDateTimeOffsetToUtcTicksConverter : ValueConverter<DateTimeOffset?, long?>
    {
        public NullableDateTimeOffsetToUtcTicksConverter()
            : base(
                v => v.HasValue ? v.Value.UtcTicks : null,
                v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : null)
        {
        }
    }
}
