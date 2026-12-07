# FlagShip - ASP.NET Core Live-Ops Game Backend

FlagShip is a production-oriented .NET 10 backend for a live mobile game. It demonstrates secure player accounts, retry-safe score ingestion, leaderboards, transactional inventory, remote configuration, analytics, admin queries, and matchmaking in one modular-monolith application.

The project is deliberately designed as something that can be explained in an interview: PostgreSQL is the source of truth, Redis accelerates shared state, feature folders keep the code navigable, and integration tests prove the important security and concurrency guarantees.

## What the project demonstrates

- ASP.NET Core Minimal APIs and dependency injection
- ASP.NET Core Identity password hashing and role management
- JWT access-token authentication and role authorization
- Hashed refresh-token storage, rotation, token families, and reuse detection
- EF Core with PostgreSQL migrations, indexes, transactions, and concurrency control
- Idempotent score submission protected by a database unique constraint
- Per-player token-bucket rate limiting
- Redis sorted-set leaderboards with PostgreSQL fallback
- Optimistic and pessimistic/serializable wallet mutation strategies
- Versioned remote configuration with ETags and conditional GET
- Batched analytics ingestion and background hourly rollups
- Indexed, projection-based admin queries
- Redis-backed and PostgreSQL-durable matchmaking
- Serilog request logging, Problem Details, OpenAPI, and health checks
- Docker Compose for the API, PostgreSQL, and Redis
- Integration tests for authentication security, retries, and race conditions
- A small Unity `UnityWebRequest` client wrapper

## Architecture at a glance

```text
Unity client / HTTP client
            |
            v
    ASP.NET Core API
      |           |
      v           v
 PostgreSQL      Redis
 source of       fast shared state:
 truth           leaderboards and matchmaking
```

FlagShip is a modular monolith. It is one deployable application, but each business capability lives in its own feature folder. This keeps transactions and deployment straightforward while leaving clear boundaries that could later be extracted into services if real load justified it.

PostgreSQL is authoritative. Redis is an optimization: leaderboard reads fall back to PostgreSQL, and matchmaking tickets remain durable in PostgreSQL if Redis is temporarily unavailable.

For design tradeoffs and future scale boundaries, read [ARCHITECTURE.md](ARCHITECTURE.md).

## How an HTTP request moves through the application

`Program.cs` is the composition root. It performs four jobs:

1. Creates the builder and loads configuration, logging, and hosting defaults.
2. Registers framework and application services with dependency injection.
3. Builds the application and configures middleware in request order.
4. Maps feature endpoints and starts Kestrel with `RunAsync`.

The request pipeline is:

```text
Request
  -> Serilog request logging
  -> centralized exception handling
  -> rate limiting
  -> authentication (who is the caller?)
  -> authorization (may the caller do this?)
  -> matched feature endpoint
  -> service / EF Core / Redis
  -> response unwinds through middleware in reverse order
```

Endpoint files are intentionally thin where domain behavior needs a service. `ApplicationDbContext` is scoped to one request/unit of work. Hosted background workers are long-lived, so they create dependency-injection scopes when they need a scoped database context.

## Project structure

```text
Program.cs                         application composition and middleware
Domain/                            persistent domain entities
Features/
  Auth/                            registration, login, refresh-token security
  Scores/                          rate-limited, idempotent score submission
  Leaderboards/                    Redis ranking and PostgreSQL fallback
  Inventory/                       atomic wallet spending and item grants
  RemoteConfig/                    versioned config, ETags, Admin publishing
  Analytics/                       batch ingestion and hourly rollup worker
  Matchmaking/                     durable tickets, Redis queue, matching worker
  Admin/                           protected player and analytics queries
Infrastructure/
  ApplicationDbContext.cs          EF Core model, relationships, indexes
  Migrations/                      committed PostgreSQL schema history
Options/                           strongly typed validated configuration
tests/FlagShip.Api.Tests/          end-to-end integration tests
unity-client/                      UnityWebRequest example client
FlagShip.http                      manual API request collection
compose.yaml                       local API/PostgreSQL/Redis environment
Dockerfile                         multi-stage non-root API image
```

## Feature flows

### 1. Registration and login

```text
POST /api/auth/register
  -> validate the request DTO
  -> Identity hashes and stores the password
  -> create a wallet with 1,000 soft currency
  -> assign the Player role
  -> create a signed access token
  -> create a cryptographically random refresh token
  -> store only the refresh token's SHA-256 hash
  -> return the raw tokens to the client
```

Access tokens are short-lived JWTs and carry user and role claims. Protected requests send them in `Authorization: Bearer <token>`.

When a refresh token is used, it is revoked and replaced. Reusing the revoked token is treated as possible theft, so the active token family is revoked. The raw refresh token is never persisted.

Start reading at:

- `Features/Auth/AuthEndpoints.cs`
- `Features/Auth/TokenService.cs`
- `Domain/RefreshToken.cs`

### 2. Retry-safe score submission

```text
POST /api/scores + Idempotency-Key
  -> authenticate the player
  -> apply the per-player rate limit
  -> check whether this player already used the key
  -> insert the score
  -> database unique index prevents concurrent duplicates
  -> update the Redis leaderboard best-effort
```

Mobile requests may be processed even when their responses are lost. A retry with the same idempotency key returns the existing result instead of inserting another score. The application check provides a friendly fast path; the unique database index is the final race-condition guard.

Start reading at `Features/Scores/ScoreEndpoints.cs` and `Domain/ScoreSubmission.cs`.

### 3. Leaderboards

```text
GET /api/leaderboards/{mode}/{period}
  -> query a Redis sorted set for fast ranking
  -> fall back to indexed PostgreSQL aggregation if Redis fails
  -> return ranked player entries
```

A Redis Lua script atomically keeps a player's highest score. Supported periods are daily, weekly, and all-time.

Start reading at `Features/Leaderboards/LeaderboardService.cs`.

### 4. Wallet and inventory

```text
POST /api/inventory/spend
  -> begin a database transaction
  -> validate the wallet balance and requested version
  -> deduct currency
  -> grant or increment the inventory item
  -> increment the wallet version
  -> commit both changes together
```

Optimistic mode expects the version observed by the client. If two requests spend version `1`, exactly one succeeds and advances the version; the other receives `409 Conflict`. The pessimistic/serializable strategy locks or strongly isolates the operation for high-contention cases.

Start reading at `Features/Inventory/InventoryService.cs`.

### 5. Remote configuration

```text
GET /api/config/{key}
  -> read the active immutable version
  -> return JSON with an ETag
  -> return 304 Not Modified when If-None-Match still matches

POST /api/config (Admin only)
  -> deactivate the previous version
  -> publish a new immutable active version
```

This allows a game team to change balance data or feature flags without shipping a new client build.

Start reading at `Features/RemoteConfig/RemoteConfigEndpoints.cs`.

### 6. Analytics

```text
POST /api/analytics/events
  -> accept a validated batch of player events
  -> store raw events

AnalyticsRollupWorker
  -> periodically creates a service scope
  -> aggregates the previous hour
  -> stores idempotent hourly rollups
```

The worker cannot retain a scoped `ApplicationDbContext`, so it uses `IServiceScopeFactory` to obtain a fresh scope for each unit of work.

Start reading at `Features/Analytics/AnalyticsEndpoints.cs` and `AnalyticsRollupWorker.cs`.

### 7. Matchmaking

```text
POST /api/matchmaking/queue
  -> create a durable PostgreSQL ticket
  -> add its ID and rating/order score to Redis

MatchmakingWorker
  -> reads queued tickets
  -> finds compatible players
  -> marks their durable ticket states as matched

GET /api/matchmaking/tickets/{id}
  -> lets the owning player poll ticket status
```

Redis provides fast ordering, while PostgreSQL durability and ticket status prevent a temporary Redis failure from losing or rematching players.

Start reading at `Features/Matchmaking/Matchmaking.cs` and `RedisMatchmakingQueue.cs`.

### 8. Admin queries

`/api/admin/*` requires the `Admin` role. Player queries use pagination, filtering, `AsNoTracking`, and projection so the API does not load complete entity graphs. Public registration assigns only the `Player` role; Admin elevation must happen through a trusted operational process.

Start reading at `Features/Admin/AdminEndpoints.cs`.

## API route summary

| Method | Route | Authentication | Purpose |
| --- | --- | --- | --- |
| `POST` | `/api/auth/register` | Public | Create a player, wallet, and tokens |
| `POST` | `/api/auth/login` | Public | Validate credentials and issue tokens |
| `POST` | `/api/auth/refresh` | Public | Rotate a refresh token |
| `POST` | `/api/scores` | Player | Submit an idempotent, rate-limited score |
| `GET` | `/api/leaderboards/{mode}/{period}` | Public | Read daily, weekly, or all-time ranking |
| `POST` | `/api/inventory/spend` | Player | Atomically spend currency and grant an item |
| `GET` | `/api/config/{key}` | Public | Retrieve active remote configuration |
| `POST` | `/api/config` | Admin | Publish a new configuration version |
| `POST` | `/api/analytics/events` | Player | Ingest a batch of analytics events |
| `POST` | `/api/matchmaking/queue` | Player | Enter matchmaking |
| `GET` | `/api/matchmaking/tickets/{id}` | Player/owner | Poll matchmaking status |
| `GET` | `/api/admin/players` | Admin | Search and paginate players |
| `GET` | `/api/admin/analytics` | Admin | Read analytics summaries |
| `GET` | `/health` | Public | Check PostgreSQL connectivity |
| `GET` | `/openapi/v1.json` | Public | Retrieve the OpenAPI document |

## Run with Docker Compose

Prerequisite: Docker Desktop with Compose.

```powershell
$env:JWT_SIGNING_KEY = "replace-with-at-least-32-random-characters"
docker compose up --build
```

Services:

- API: `http://localhost:8080`
- OpenAPI: `http://localhost:8080/openapi/v1.json`
- Health: `http://localhost:8080/health`
- PostgreSQL: port `5432`
- Redis: port `6379`

Use [FlagShip.http](FlagShip.http) to run the main demo flow. Copy tokens returned by registration or login into the variables at the top of that file.

Stop the environment with:

```powershell
docker compose down
```

## Run without Docker

If PostgreSQL and Redis are already running locally with the values in `appsettings.json`:

```powershell
$env:Database__MigrateOnStartup = "true"
dotnet run --project FlagShip.Api.csproj --urls http://localhost:5000
```

Redis failures degrade supported features to their PostgreSQL behavior, but the health endpoint returns `503` when PostgreSQL is unavailable because the database is required.

## Tests

Tests use relational SQLite in shared-memory mode, so Docker, PostgreSQL, and Redis are not required:

```powershell
dotnet test FlagShip.slnx
```

The integration suite starts the real API in memory and proves three high-value behaviors:

1. Refresh tokens are stored only as hashes, rotation succeeds, and reuse is rejected.
2. Repeating a score request with one idempotency key creates only one score.
3. Two simultaneous optimistic wallet spends allow exactly one success.

Read `tests/FlagShip.Api.Tests/ApiFlowTests.cs` after understanding the matching feature. The tests are executable documentation for the project's most important guarantees.

## Database migrations

Restore the local EF Core tool and apply the committed migration:

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update --project FlagShip.Api.csproj
```

Create a migration after changing the EF model:

```powershell
dotnet tool run dotnet-ef migrations add DescribeTheChange --project FlagShip.Api.csproj --output-dir Infrastructure/Migrations
```

Always inspect generated migrations before applying them.

## Configuration and secrets

`appsettings.json` contains development defaults only. ASP.NET Core environment variables use double underscores for nested keys:

```text
ConnectionStrings__Postgres
ConnectionStrings__Redis
Jwt__SigningKey
Database__MigrateOnStartup
```

Never deploy the checked-in development JWT signing key or development database password. Store real secrets in the deployment platform's secret manager.

## Unity client

`unity-client/FlagShipApiClient.cs` demonstrates login, authenticated score submission, leaderboard retrieval, and remote-config retrieval with `UnityWebRequest`.

It is intentionally excluded from the backend `.csproj` because Unity supplies the `UnityEngine` assemblies. Copy it into a Unity project's `Assets/Scripts` directory to use it. It is a transport example, not a complete Unity scene, secure token store, or automatic refresh implementation.

## Suggested self-study order

### Session 1: Startup and request processing

1. Read `Program.cs` from top to bottom.
2. Identify registrations, middleware, endpoint mapping, and startup migration code.
3. Explain the difference between `CreateBuilder`, `Build`, and `RunAsync`.
4. Explain why authentication comes before authorization.

### Session 2: EF Core and persistence

1. Read every entity in `Domain/`.
2. Match each `DbSet` and index in `ApplicationDbContext` to a feature requirement.
3. Inspect the initial migration.
4. Explain why `DbContext` is scoped and why database constraints still matter when code validates first.

### Session 3: Authentication security

1. Trace register, login, token creation, and token rotation.
2. Locate where passwords and refresh tokens are hashed.
3. Draw the refresh-token family after two successful rotations.
4. Explain what happens when the first token is replayed.

### Session 4: Retries and caching

1. Trace a score request with an idempotency key.
2. Find the database uniqueness guarantee.
3. Follow the score into Redis.
4. Explain the leaderboard fallback and the consistency tradeoff.

### Session 5: Transactions and concurrency

1. Trace one inventory spend from HTTP request to commit.
2. Compare optimistic and pessimistic strategies.
3. Run the simultaneous-spend test.
4. Explain why currency deduction and item grant must share a transaction.

### Session 6: Live operations and workers

1. Trace ETag handling for remote config.
2. Follow an analytics event into its hourly rollup.
3. Follow a matchmaking ticket through Redis and PostgreSQL.
4. Explain why hosted workers create scopes.

### Session 7: Operations and interview defense

1. Run the Compose environment and execute `FlagShip.http`.
2. Inspect logs, Problem Details, OpenAPI, and health behavior.
3. Read the tests as proof of the claims in this README.
4. Practice the questions in [TALKING_POINTS.md](TALKING_POINTS.md).
5. State what is implemented, what is deliberately simplified, and what you would change at scale.

## Interview-ready tradeoffs

- **Why a modular monolith?** It keeps deployment and ACID transactions simple at this scale while maintaining feature boundaries. Splitting it prematurely would add network and consistency costs without demonstrated load.
- **Why PostgreSQL plus Redis?** PostgreSQL provides durable authoritative state and constraints. Redis provides efficient ranking and shared queue ordering. Correctness does not depend solely on volatile cache data.
- **Why both application checks and constraints?** Checks improve normal responses, but simultaneous requests can pass the same check. Database constraints and concurrency control close that race.
- **Why background workers inside the API?** It is simple for a portfolio-sized deployment. At higher scale, analytics and matchmaking workers would move into separate processes using a durable queue or message broker.
- **What is not production-complete?** There is no public deployment in this repository, no external secret manager, no outbox for PostgreSQL-to-Redis updates, no complete Unity demo UI, and no distributed worker coordination. These are explicit next steps, not hidden claims.

## Resume bullet

> Built a containerized ASP.NET Core 10 live-ops backend using PostgreSQL, EF Core, Redis, and Identity; implemented hashed rotating refresh tokens with reuse detection, idempotent score ingestion, cached leaderboards, transactional inventory with concurrency control, background analytics rollups, durable matchmaking, and integration tests for retry and race-condition correctness.

## Further reading in this repository

- [ARCHITECTURE.md](ARCHITECTURE.md) - architectural decisions and scale-out direction
- [TALKING_POINTS.md](TALKING_POINTS.md) - framework and interview explanations
- [notes.md](notes.md) - learning notes from the original ramp-up
- [FlagShip.http](FlagShip.http) - executable manual request sequence
