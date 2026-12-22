using HookRelay.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HookRelay.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HookRelayDbContext>();
        var databaseOptions = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("HookRelay.Database");

        await db.Database.EnsureCreatedAsync(cancellationToken);

        if (IsSqlite(databaseOptions.Provider))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
            await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;", cancellationToken);
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;", cancellationToken);
        }

        logger.LogInformation("Database initialized using provider {Provider}", databaseOptions.Provider);
    }

    public static bool IsSqlite(string? provider) =>
        string.IsNullOrWhiteSpace(provider)
        || provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)
        || provider.Equals("SQLite", StringComparison.OrdinalIgnoreCase);

    public static bool IsPostgreSql(string? provider) =>
        provider is not null
        && (provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase)
            || provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase)
            || provider.Equals("Npgsql", StringComparison.OrdinalIgnoreCase));
}
