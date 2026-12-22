using System.Text;
using System.Text.Json;
using HookRelay.Api.Contracts;
using HookRelay.Api.Validation;
using HookRelay.Core.Enums;
using HookRelay.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace HookRelay.Api.Endpoints;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapHookRelayApi(this IEndpointRouteBuilder app)
    {
        var subscriptions = app.MapGroup("/api/subscriptions").WithTags("Subscriptions");
        subscriptions.MapPost("/", CreateSubscription)
            .AddEndpointFilter<ValidationFilter<CreateSubscriptionRequest>>()
            .WithName("CreateSubscription");
        subscriptions.MapGet("/", ListSubscriptions).WithName("ListSubscriptions");
        subscriptions.MapGet("/{id:guid}", GetSubscription).WithName("GetSubscription");
        subscriptions.MapPatch("/{id:guid}", UpdateSubscription)
            .AddEndpointFilter<ValidationFilter<UpdateSubscriptionRequest>>()
            .WithName("UpdateSubscription");
        subscriptions.MapDelete("/{id:guid}", DeleteSubscription).WithName("DeleteSubscription");
        subscriptions.MapPost("/{id:guid}/rotate-secret", RotateSecret).WithName("RotateSecret");

        var events = app.MapGroup("/api/events").WithTags("Events");
        events.MapPost("/", IngestEvent)
            .AddEndpointFilter<ValidationFilter<IngestEventRequest>>()
            .WithName("IngestEvent");
        events.MapGet("/{id:guid}", GetEvent).WithName("GetEvent");

        var deliveries = app.MapGroup("/api/deliveries").WithTags("Deliveries");
        deliveries.MapGet("/", ListDeliveries).WithName("ListDeliveries");
        deliveries.MapGet("/{id:guid}/attempts", GetAttempts).WithName("GetDeliveryAttempts");
        deliveries.MapPost("/{id:guid}/replay", ReplayDelivery).WithName("ReplayDelivery");

        app.MapPost("/api/dlq/replay-all", ReplayAllDeadLetters)
            .WithTags("DeadLetterQueue")
            .WithName("ReplayAllDeadLetters");

        app.MapGet("/health", Health).WithTags("Operations").WithName("Health");
        app.MapGet("/metrics", Metrics).WithTags("Operations").WithName("Metrics");

        return app;
    }

    private static async Task<IResult> CreateSubscription(
        CreateSubscriptionRequest request,
        SubscriptionService subscriptions,
        CancellationToken cancellationToken)
    {
        var created = await subscriptions.CreateAsync(new CreateSubscriptionCommand(
            request.TargetUrl,
            request.EventTypes,
            request.Secret,
            request.MaxAttempts,
            request.TimeoutSeconds,
            request.CustomHeaders), cancellationToken);

        return Results.Created($"/api/subscriptions/{created.Id}", SubscriptionResponse.From(created));
    }

    private static async Task<IResult> ListSubscriptions(SubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        var items = await subscriptions.ListAsync(cancellationToken);
        return Results.Ok(items.Select(s => SubscriptionResponse.From(s)));
    }

    private static async Task<IResult> GetSubscription(Guid id, SubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        var subscription = await subscriptions.GetAsync(id, cancellationToken);
        return subscription is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Subscription not found.")
            : Results.Ok(SubscriptionResponse.From(subscription));
    }

    private static async Task<IResult> UpdateSubscription(
        Guid id,
        UpdateSubscriptionRequest request,
        SubscriptionService subscriptions,
        CancellationToken cancellationToken)
    {
        var updated = await subscriptions.UpdateAsync(id, new UpdateSubscriptionCommand(
            request.TargetUrl,
            request.EventTypes,
            request.MaxAttempts,
            request.TimeoutSeconds,
            request.CustomHeaders,
            request.IsActive), cancellationToken);

        return updated is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Subscription not found.")
            : Results.Ok(SubscriptionResponse.From(updated));
    }

    private static async Task<IResult> DeleteSubscription(Guid id, SubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        var deleted = await subscriptions.DeleteAsync(id, cancellationToken);
        return deleted
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Subscription not found.");
    }

    private static async Task<IResult> RotateSecret(Guid id, SubscriptionService subscriptions, CancellationToken cancellationToken)
    {
        var rotated = await subscriptions.RotateSecretAsync(id, cancellationToken);
        return rotated is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Subscription not found.")
            : Results.Ok(SubscriptionResponse.From(rotated));
    }

    private static async Task<IResult> IngestEvent(
        IngestEventRequest request,
        HttpContext httpContext,
        EventIngestionService ingestion,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
        var payloadJson = request.Payload.GetRawText();
        var result = await ingestion.IngestAsync(new IngestEventCommand(request.EventType, payloadJson, idempotencyKey), cancellationToken);

        using var document = JsonDocument.Parse(result.Event.PayloadJson);
        var response = new IngestEventResponse(
            result.Event.Id,
            result.Event.EventType,
            document.RootElement.Clone(),
            result.Event.IdempotencyKey,
            result.Event.CreatedAt,
            result.Created,
            result.DeliveryCount);

        return result.Created
            ? Results.Created($"/api/events/{result.Event.Id}", response)
            : Results.Ok(response);
    }

    private static async Task<IResult> GetEvent(Guid id, EventIngestionService ingestion, CancellationToken cancellationToken)
    {
        var webhookEvent = await ingestion.GetAsync(id, cancellationToken);
        return webhookEvent is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Event not found.")
            : Results.Ok(EventResponse.From(webhookEvent));
    }

    private static async Task<IResult> ListDeliveries(
        DeliveryService deliveries,
        [FromQuery] string? status,
        [FromQuery] Guid? subscriptionId,
        [FromQuery] Guid? eventId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        DeliveryStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DeliveryStatus>(status, ignoreCase: true, out var value))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["status"] = ["Status must be one of Pending, InFlight, Retrying, Delivered, DeadLettered."]
                });
            }

            parsedStatus = value;
        }

        var result = await deliveries.QueryAsync(new DeliveryQuery(parsedStatus, subscriptionId, eventId, page, pageSize), cancellationToken);
        return Results.Ok(new PagedResponse<DeliverySummaryResponse>(
            result.Items.Select(DeliverySummaryResponse.From).ToList(),
            result.Page,
            result.PageSize,
            result.TotalCount));
    }

    private static async Task<IResult> GetAttempts(Guid id, DeliveryService deliveries, CancellationToken cancellationToken)
    {
        var attempts = await deliveries.GetAttemptsAsync(id, cancellationToken);
        return attempts is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Delivery not found.")
            : Results.Ok(attempts.Select(AttemptResponse.From));
    }

    private static async Task<IResult> ReplayDelivery(Guid id, DeliveryService deliveries, CancellationToken cancellationToken)
    {
        try
        {
            var delivery = await deliveries.ReplayAsync(id, cancellationToken);
            return delivery is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Delivery not found.")
                : Results.Ok(DeliverySummaryResponse.From(delivery));
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Delivery cannot be replayed.", detail: ex.Message);
        }
    }

    private static async Task<IResult> ReplayAllDeadLetters(
        DeliveryService deliveries,
        [FromQuery] Guid? subscriptionId,
        CancellationToken cancellationToken)
    {
        var count = await deliveries.ReplayDeadLettersAsync(subscriptionId, cancellationToken);
        return Results.Ok(new ReplayAllResponse(count));
    }

    private static async Task<IResult> Health(MetricsService metrics, CancellationToken cancellationToken)
    {
        var canConnect = await metrics.CanConnectAsync(cancellationToken);
        var response = new HealthResponse(
            canConnect ? "Healthy" : "Unhealthy",
            canConnect ? "up" : "down",
            DateTimeOffset.UtcNow);

        return canConnect
            ? Results.Ok(response)
            : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> Metrics(HttpContext httpContext, MetricsService metrics, CancellationToken cancellationToken)
    {
        var snapshot = await metrics.GetSnapshotAsync(cancellationToken);
        var accept = httpContext.Request.Headers.Accept.ToString();
        if (accept.Contains("text/plain", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Text(ToPrometheus(snapshot), "text/plain; version=0.0.4; charset=utf-8");
        }

        return Results.Ok(MetricsResponse.From(snapshot));
    }

    private static string ToPrometheus(MetricsSnapshot snapshot)
    {
        var builder = new StringBuilder();
        AppendGauge(builder, "hookrelay_events_total", "Total ingested events.", snapshot.TotalEvents);
        AppendGauge(builder, "hookrelay_deliveries_total", "Total delivery records.", snapshot.TotalDeliveries);
        AppendGauge(builder, "hookrelay_deliveries_pending", "Deliveries waiting to be attempted.", snapshot.Pending);
        AppendGauge(builder, "hookrelay_deliveries_inflight", "Deliveries currently in flight.", snapshot.InFlight);
        AppendGauge(builder, "hookrelay_deliveries_retrying", "Deliveries scheduled for retry.", snapshot.Retrying);
        AppendGauge(builder, "hookrelay_deliveries_delivered", "Successfully delivered webhooks.", snapshot.Delivered);
        AppendGauge(builder, "hookrelay_deliveries_dead_lettered", "Dead-lettered deliveries.", snapshot.DeadLettered);
        AppendGauge(builder, "hookrelay_subscriptions_total", "Total subscriptions.", snapshot.TotalSubscriptions);
        AppendGauge(builder, "hookrelay_subscriptions_active", "Active subscriptions.", snapshot.ActiveSubscriptions);
        AppendGauge(builder, "hookrelay_delivery_latency_ms_avg", "Average successful delivery latency in milliseconds.", snapshot.AverageLatencyMs);
        AppendGauge(builder, "hookrelay_delivery_success_rate", "Success rate among terminal deliveries.", snapshot.SuccessRate);
        return builder.ToString();
    }

    private static void AppendGauge(StringBuilder builder, string name, string help, double value)
    {
        builder.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
        builder.Append("# TYPE ").Append(name).Append(" gauge\n");
        builder.Append(name).Append(' ').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
    }
}
