# HookRelay

Reliable webhook and transactional outbox delivery engine in C# / ASP.NET Core.

[![CI](https://github.com/JohnyKid123/HookRelay/actions/workflows/ci.yml/badge.svg)](https://github.com/JohnyKid123/HookRelay/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

HookRelay ingests domain events, fans them out to matching HTTP subscriptions inside a database transaction, and delivers signed payloads from a bounded worker pool. Failed deliveries retry with exponential backoff and jitter, trip a per-endpoint circuit breaker, and land in a dead-letter queue that can be replayed.

The default local run and the full test suite use SQLite. PostgreSQL is available through configuration and Docker Compose.

## Architecture

```mermaid
flowchart LR
    Producer[Event producer] -->|POST /api/events| Api[HookRelay API]
    Api -->|atomic write| Outbox[(Events + Deliveries)]
    Outbox --> Worker[Delivery worker pool]
    Worker -->|HMAC-SHA256 signed POST| Targets[Subscriber endpoints]
    Worker -->|retry with backoff| Outbox
    Worker -->|max attempts exhausted| DLQ[Dead-letter queue]
    DLQ -->|POST /api/deliveries/id/replay| Outbox
    Worker --> CB[Per-endpoint circuit breaker]
```

Ingestion is the outbox write: the event row and every matching delivery row commit together. Workers claim due deliveries, sign the body, and record an attempt audit log for every HTTP call.

## Features

- Subscription CRUD with exact and wildcard event filters (`order.created`, `order.*`, `*`)
- Optional caller-supplied signing secret, otherwise a 256-bit secret is generated
- Secret rotation without recreating the subscription
- Idempotent ingestion via the `Idempotency-Key` header
- Transactional outbox fan-out to matching active subscriptions
- HMAC-SHA256 signatures with timestamp and delivery id headers
- Bounded worker concurrency using `Channel<T>` and a fixed consumer pool
- Exponential backoff with additive jitter
- Per-endpoint circuit breaker: Closed → Open → HalfOpen → Closed
- Dead-letter queue with single and batch replay
- Attempt audit log: HTTP status, latency, error snippet, timestamp
- `/health` database check and `/metrics` in JSON or Prometheus text
- RFC 7807 `ProblemDetails` validation and error responses
- OpenAPI / Swagger UI
- SQLite by default, PostgreSQL via configuration
- Docker multi-stage image, Compose stack, GitHub Actions CI

## Design decisions

**Transactional outbox.** Delivery rows are written in the same transaction as the event. A crash after commit still leaves durable work for the worker; a crash before commit leaves neither the event nor phantom deliveries.

**Claim-then-deliver.** Workers atomically move `Pending`/`Retrying` rows to `InFlight` before HTTP. On process start, leftover `InFlight` rows are recovered to `Retrying` so a crash cannot strand work.

**SQLite for the inner loop.** Local development and tests need zero external services. WAL mode and a busy timeout keep the worker and API on the same file. PostgreSQL is the Compose/runtime option when you want a server database.

**EnsureCreated instead of migrations.** The schema is created on startup for both providers. That keeps the dual-provider story simple for a portfolio service; a production deployment would switch to provider-specific migrations.

**Circuit breaker sits in front of HTTP, not in front of retry accounting.** An open circuit reschedules the delivery until cooldown without consuming an attempt. Half-open allows a probe; success closes the circuit, failure opens it again.

**Replay resets the attempt budget, not the audit log.** Dead-lettered deliveries return to `Pending` with a fresh attempt counter. Historical attempts stay queryable and new attempts continue the audit sequence.

## Quickstart

Requires the .NET 10 SDK.

```bash
dotnet restore
dotnet run --project src/HookRelay.Api
```

The API listens on `http://localhost:5080`. Swagger UI is at `http://localhost:5080/swagger`. SQLite creates `hookrelay.db` in the API working directory.

### curl walkthrough

Create a subscription. If you omit `secret`, HookRelay generates one and returns it once in the response body.

```bash
curl -sS -X POST http://localhost:5080/api/subscriptions \
  -H "Content-Type: application/json" \
  -d '{
    "targetUrl": "https://example.com/hooks",
    "eventTypes": ["order.*", "payment.failed"],
    "maxAttempts": 5,
    "timeoutSeconds": 10
  }'
```

Ingest an event. Repeat the same `Idempotency-Key` to receive the original event without creating a second set of deliveries.

```bash
curl -sS -X POST http://localhost:5080/api/events \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: evt-1001" \
  -d '{
    "eventType": "order.created",
    "payload": { "orderId": "ord_123", "total": 42.5 }
  }'
```

Inspect delivery state and the attempt log:

```bash
curl -sS "http://localhost:5080/api/deliveries?status=Delivered"
curl -sS http://localhost:5080/api/deliveries/<delivery-id>/attempts
curl -sS http://localhost:5080/metrics
curl -sS -H "Accept: text/plain" http://localhost:5080/metrics
```

Replay a dead-lettered delivery:

```bash
curl -sS -X POST http://localhost:5080/api/deliveries/<delivery-id>/replay
curl -sS -X POST "http://localhost:5080/api/dlq/replay-all?subscriptionId=<subscription-id>"
```

### Docker Compose

```bash
docker compose up --build
```

The API is published on `http://localhost:8080` and uses PostgreSQL. The Compose password is a local development default; replace it before any shared deployment.

## Signature verification

Each delivery includes:

| Header | Meaning |
| --- | --- |
| `X-HookRelay-Signature` | `sha256=` plus lowercase hex HMAC-SHA256 |
| `X-HookRelay-Timestamp` | Unix timestamp in seconds |
| `X-HookRelay-Delivery-Id` | Unique delivery id |
| `X-HookRelay-Event-Id` | Source event id |
| `X-HookRelay-Event-Type` | Event type |

The signed payload is `{timestamp}.{rawBody}`. Verify with a constant-time comparison and reject stale timestamps.

```csharp
using System.Security.Cryptography;
using System.Text;

static bool VerifyHookRelaySignature(
    string secret,
    string rawBody,
    string timestampHeader,
    string signatureHeader,
    TimeSpan tolerance)
{
    if (!long.TryParse(timestampHeader, out var timestamp))
    {
        return false;
    }

    var age = (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(timestamp)).Duration();
    if (age > tolerance)
    {
        return false;
    }

    var signedPayload = $"{timestamp}.{rawBody}";
    var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(signedPayload));
    var expected = "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();

    var expectedBytes = Encoding.UTF8.GetBytes(expected);
    var actualBytes = Encoding.UTF8.GetBytes(signatureHeader);
    return expectedBytes.Length == actualBytes.Length
        && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
}
```

## API reference

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/subscriptions` | Create a subscription |
| `GET` | `/api/subscriptions` | List subscriptions |
| `GET` | `/api/subscriptions/{id}` | Get a subscription |
| `PATCH` | `/api/subscriptions/{id}` | Update URL, filters, retry policy, headers, or active flag |
| `DELETE` | `/api/subscriptions/{id}` | Delete a subscription |
| `POST` | `/api/subscriptions/{id}/rotate-secret` | Rotate the signing secret |
| `POST` | `/api/events` | Ingest an event; optional `Idempotency-Key` |
| `GET` | `/api/events/{id}` | Event details and delivery statuses |
| `GET` | `/api/deliveries` | Filter by `status`, `subscriptionId`, `eventId`; paginate with `page` and `pageSize` |
| `GET` | `/api/deliveries/{id}/attempts` | Attempt audit log |
| `POST` | `/api/deliveries/{id}/replay` | Re-enqueue a dead-lettered or retrying delivery |
| `POST` | `/api/dlq/replay-all` | Replay dead-lettered deliveries; optional `subscriptionId` |
| `GET` | `/health` | Liveness plus database connectivity |
| `GET` | `/metrics` | JSON metrics, or Prometheus text when `Accept: text/plain` |

Delivery statuses: `Pending`, `InFlight`, `Retrying`, `Delivered`, `DeadLettered`.

## Configuration

| Key | Default | Purpose |
| --- | --- | --- |
| `Database:Provider` | `Sqlite` | `Sqlite` or `PostgreSQL` |
| `ConnectionStrings:Default` | `Data Source=hookrelay.db;Cache=Shared` | Database connection string |
| `Delivery:WorkerCount` | `4` | Concurrent delivery consumers |
| `Delivery:BaseDelayMs` | `1000` | First retry delay before jitter |
| `Delivery:MaxDelayMs` | `60000` | Backoff cap |
| `Delivery:JitterFactor` | `0.2` | Additive jitter fraction |
| `Delivery:CircuitBreakerFailureThreshold` | `5` | Consecutive failures that open the circuit |
| `Delivery:CircuitBreakerCooldownSeconds` | `30` | Open-circuit cooldown |

## Tests

```bash
dotnet test
```

Unit tests cover HMAC signing and constant-time verification, wildcard event matching, backoff/jitter bounds, and circuit breaker transitions.

Integration tests host the API with `WebApplicationFactory<Program>` and a real in-process Kestrel webhook receiver. They cover subscription CRUD and secret rotation, idempotent ingestion, signed end-to-end delivery, retry after HTTP 500, DLQ replay, circuit breaker trip and recovery, and health/metrics.

## Solution layout

```
src/HookRelay.Core            Domain entities, HMAC, matcher, backoff, circuit breaker
src/HookRelay.Infrastructure  EF Core, outbox ingestion, HTTP client, delivery worker
src/HookRelay.Api             Minimal APIs, validation, health, metrics, OpenAPI
tests/HookRelay.UnitTests
tests/HookRelay.IntegrationTests
```

## License

MIT. See [LICENSE](LICENSE).
