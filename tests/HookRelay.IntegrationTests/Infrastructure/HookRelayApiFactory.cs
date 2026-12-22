using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace HookRelay.IntegrationTests.Infrastructure;

public sealed class HookRelayApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath;
    private readonly Dictionary<string, string?> _overrides;

    public HookRelayApiFactory(IDictionary<string, string?>? overrides = null)
    {
        _databasePath = Path.Combine(Path.GetTempPath(), $"hookrelay-it-{Guid.NewGuid():N}.db");
        _overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:Default"] = $"Data Source={_databasePath};Cache=Shared",
            ["Database:Provider"] = "Sqlite",
            ["Delivery:WorkerCount"] = "2",
            ["Delivery:PollIntervalMs"] = "50",
            ["Delivery:BatchSize"] = "10",
            ["Delivery:ChannelCapacity"] = "32",
            ["Delivery:BaseDelayMs"] = "80",
            ["Delivery:MaxDelayMs"] = "250",
            ["Delivery:JitterFactor"] = "0",
            ["Delivery:DefaultMaxAttempts"] = "5",
            ["Delivery:DefaultTimeoutSeconds"] = "5",
            ["Delivery:CircuitBreakerFailureThreshold"] = "5",
            ["Delivery:CircuitBreakerCooldownSeconds"] = "30",
            ["Swagger:Enabled"] = "false",
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning"
        };

        if (overrides is not null)
        {
            foreach (var pair in overrides)
            {
                _overrides[pair.Key] = pair.Value;
            }
        }
    }

    public string DatabasePath => _databasePath;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var pair in _overrides)
        {
            if (pair.Value is not null)
            {
                builder.UseSetting(pair.Key, pair.Value);
            }
        }

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(_overrides);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        TryDelete(_databasePath);
        TryDelete(_databasePath + "-shm");
        TryDelete(_databasePath + "-wal");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // best-effort cleanup of SQLite files
        }
    }
}
