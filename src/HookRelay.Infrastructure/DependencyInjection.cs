using HookRelay.Core.Abstractions;
using HookRelay.Core.Delivery;
using HookRelay.Core.Time;
using HookRelay.Infrastructure.Workers;
using HookRelay.Infrastructure.Http;
using HookRelay.Infrastructure.Options;
using HookRelay.Infrastructure.Persistence;
using HookRelay.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HookRelay.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddHookRelayInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<DeliveryOptions>(configuration.GetSection(DeliveryOptions.SectionName));

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IRandomSource, SystemRandomSource>();
        services.AddSingleton(sp =>
        {
            var delivery = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DeliveryOptions>>().Value;
            var random = sp.GetRequiredService<IRandomSource>();
            return new BackoffCalculator(new BackoffOptions
            {
                BaseDelayMs = delivery.BaseDelayMs,
                MaxDelayMs = delivery.MaxDelayMs,
                JitterFactor = delivery.JitterFactor
            }, random);
        });

        var provider = configuration.GetSection(DatabaseOptions.SectionName)["Provider"] ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("Default")
            ?? "Data Source=hookrelay.db;Cache=Shared";

        services.AddDbContext<HookRelayDbContext>(options =>
        {
            if (DatabaseInitializer.IsPostgreSql(provider))
            {
                options.UseNpgsql(connectionString);
            }
            else
            {
                options.UseSqlite(connectionString);
            }
        });

        services.AddHttpClient(WebhookHttpClient.HttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        });

        services.AddScoped<WebhookHttpClient>();
        services.AddScoped<SubscriptionService>();
        services.AddScoped<EventIngestionService>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<MetricsService>();
        services.AddHostedService<DeliveryWorker>();

        return services;
    }
}
