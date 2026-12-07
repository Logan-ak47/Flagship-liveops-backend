# FlagShip Architecture

FlagShip is a modular-monolith ASP.NET Core 10 live-ops backend. A modular monolith keeps transactions and deployment simple for a portfolio-sized system while feature folders create boundaries that can later become services.

## Runtime topology

```text
Unity / HTTP clients
        |
ASP.NET Core API (stateless, horizontally scalable)
   |                 |
PostgreSQL         Redis
source of truth    leaderboards / fast shared state
```

PostgreSQL is authoritative. Redis leaderboard failures degrade to indexed EF Core aggregation queries rather than failing the public read API.

## Security

- ASP.NET Core Identity hashes passwords using its versioned password hasher.
- JWT access tokens are short-lived and contain user/role claims.
- Refresh tokens are 512-bit random values. Only SHA-256 hashes are persisted.
- Rotation revokes the used token and links its replacement.
- Reuse of a revoked token marks the event and revokes the active token family.
- Admin endpoints use role authorization; secrets are supplied through environment configuration in deployment.

## Correctness patterns

- Score submission requires an idempotency key with a database uniqueness constraint. The constraint is the final race-condition guard.
- Wallet mutation supports optimistic version checks and a pessimistic/serializable transaction strategy.
- Remote config versions are immutable; one version is active and responses use ETags plus conditional GET.
- Analytics ingestion is batched; a scoped background worker calculates idempotent hourly rollups.
- Matchmaking tickets are durable in PostgreSQL, ordered in a Redis sorted set, and matched by a background worker. PostgreSQL is the fallback when Redis is unavailable; ticket status prevents rematching after a failed Redis dequeue.

## Data-access decisions

- `DbContext` is scoped per request/unit of work.
- Read-heavy projections use `AsNoTracking`.
- Composite unique indexes enforce idempotency and version uniqueness.
- Projection-based admin queries avoid loading entity graphs and N+1 queries.
- PostgreSQL migrations are committed and can run on container startup.

## Production evolution

The next scale boundary would split analytics ingestion and matchmaking workers from the HTTP process, add an outbox for Redis updates, and replace periodic polling with a durable message broker. Those costs are intentionally deferred until load justifies them.
