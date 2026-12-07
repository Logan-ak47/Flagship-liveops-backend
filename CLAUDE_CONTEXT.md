# Backend Ramp-Up Context

## Delivery-mode update

The user changed the plan from guided implementation to a portfolio-first build. FlagShip is now implemented as a modular-monolith ASP.NET Core 10 API rather than the earlier tutorial CRUD service.

Current delivered state:

- PostgreSQL EF Core model and committed initial migration
- ASP.NET Core Identity, JWT access tokens, hashed refresh tokens, rotation and reuse detection
- Role authorization (`Player`, `Admin`)
- Idempotent/rate-limited score submission
- Redis sorted-set leaderboards with PostgreSQL fallback
- Transactional wallet/inventory with optimistic and pessimistic/serializable strategies
- Versioned remote config with ETags and conditional GET
- Batched analytics ingestion and background hourly rollups
- Projection-based, indexed admin queries
- Redis-backed, PostgreSQL-durable matchmaking with a background worker
- Serilog, Problem Details, OpenAPI, health endpoint, Dockerfile and Compose stack
- Unity `UnityWebRequest` client wrapper
- Integration tests proving refresh-token hashing/reuse detection, score idempotency, and simultaneous wallet correctness
- Architecture, README, HTTP demo, and resume bullet

Verification completed:

- `dotnet build FlagShip.slnx --no-restore`: clean, zero warnings
- Integration tests: 3/3 passing
- OpenAPI smoke test: HTTP 200
- Health without local infrastructure: HTTP 503 as designed
- NuGet vulnerable-package audit: no known vulnerable packages

Local limitation: Docker is not installed, so the Compose stack cannot be executed on this machine yet. A public deployment also requires the user's hosting account/credentials. Do not claim public deployment until that external step is completed.

## Goal

Ramp up an experienced C#/Unity engineer on ASP.NET Core, then build the FlagShip game backend portfolio project. The learner types the first implementation of every new concept; the mentor explains, reviews, and corrects rather than generating learning code.

## Environment

- Workspace: `D:\Backend`
- SDK: .NET SDK 10.0.403
- Target framework: `net10.0`
- Project SDK: `Microsoft.NET.Sdk.Web`
- Current style: ASP.NET Core minimal APIs

## Phase 1 Status

### Session 1 completed: service anatomy, routing, and model binding

Implemented and exercised:

- `WebApplication.CreateBuilder`, `Build`, and `Run`
- `GET /` plain-text response
- `GET /health` JSON response with a UTC timestamp
- Route binding and the `:int` constraint with `GET /players/{id:int}`
- Query-string binding with `GET /players/search`
- JSON request-body binding with `POST /players`
- Separate `CreatePlayerRequest` and `PlayerCreatedResponse` records
- `Results.Created` with a `Location` header
- Confirmed JSON versus plain-text content negotiation behavior
- Confirmed route-constraint failure produces 404 and query conversion failure produces 400

The project builds successfully on .NET 10. The API currently uses temporary responses and does not persist players.

## Quiz Assessment

1. Host lifecycle: borderline. Learner knows the order but needs precise responsibilities for builder, build, and run.
2. 404 versus 400: conceptually correct; needs endpoint-selection/model-binding terminology.
3. 201 and Location: interview-failing on first attempt; learner stated they did not know and was given the correct explanation.

### Session 2 completed: dependency injection and service lifetimes

Implemented and exercised:

- Registered abstractions and implementations with the built-in container.
- Observed transient, scoped, and singleton behavior with `IInstanceProbe`.
- Moved player behavior from endpoint lambdas into `IPlayerService` and `PlayerService`.
- Injected route-bound values, body-bound DTOs, and DI services into minimal API handlers.
- Used constructor injection in `PlayerSummaryService`.
- Enabled `ValidateScopes` and `ValidateOnBuild`.
- Deliberately registered `PlayerSummaryService` as singleton while it depended on scoped `IPlayerService`.
- Observed the captive-dependency startup failure and repaired it by aligning both services as scoped.

The project builds successfully. `PlayerService` still returns temporary data; persistence remains deliberately deferred.

Session 2 quiz assessment:

1. Lifetime behavior: mostly strong. Learner understands resolution behavior but should say "same instance," not "same response."
2. Captive dependency: borderline. Learner correctly identified lifetime extension and the term, but could not state a concrete EF Core failure.
3. Interface registration: interview-failing on first attempt. Learner did not yet explain abstraction/implementation mapping, substitution, or container-owned construction.

### Session 3 completed: middleware, errors, configuration, and validation

Implemented and exercised:

- Added request-timing middleware using structured logging.
- Observed request-path execution before `await next` and response-path execution afterward.
- Demonstrated why reading the status before downstream execution sees the default 200.
- Added centralized exception handling and standardized Problem Details responses.
- Confirmed production responses hide exception details while server logs retain them.
- Added strongly typed `PlayerOptions` bound from `appsettings.json`.
- Added options validation with `ValidateOnStart` so invalid deployment configuration fails startup.
- Added .NET 10 Minimal API validation through `AddValidation` and DataAnnotations.
- Added `[Required]` validation to `CreatePlayerRequest`.
- Added configuration-driven maximum player-name validation returning `ValidationProblem` and HTTP 400.
- Removed the DI lifetime teaching probes and debug endpoints after completing their lessons.

The project builds successfully and player endpoints work at runtime. The service still uses temporary player data; persistence remains deliberately deferred.

Session 3 quiz assessment:

1. Middleware ordering: mostly strong. Learner correctly explained default 200 and downstream timing, but should explicitly state request order and reverse response order.
2. Error classification: strong. Correctly distinguished server exception/500, client input/400, and invalid configuration/startup failure.
3. Options pattern: strong. Correctly explained typed binding, validation, DI/testability, and the roles of `IOptions`, `IOptionsSnapshot`, and `IOptionsMonitor`.

## Next Session

Session 4: EF Core foundations.

1. Choose and configure the Phase 1 database provider.
2. Introduce entities versus HTTP DTOs.
3. Add `DbContext` with its scoped lifetime.
4. Create and inspect the first migration.
5. Replace temporary player storage with database-backed behavior.

Continue to keep critical domain behavior out of endpoint lambdas. Do not introduce advanced query optimization until the database foundation is working.

## Working Agreements

- The learner writes the first implementation of new concepts.
- Map concepts to Django and Unity/game-server experience.
- End every session in a runnable state with three graded interview questions.
- Maintain `notes.md` as an evolving practical notebook of completed concepts, observed behavior, mistakes, and interview-ready explanations.
- Treat proposed features outside the plan as v2 unless strongly justified.
- If the learner returns after a gap, continue with the next small task without an autopsy.
