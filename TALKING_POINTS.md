# ASP.NET Core Talking Points

## Application startup

### Decision

Use the modern minimal-hosting model for the ramp-up API.

### Responsibilities

- `WebApplication.CreateBuilder(args)` creates the host builder and loads the standard configuration, logging, environment, and dependency-injection setup.
- Registrations are added to `builder.Services` before building.
- `builder.Build()` creates the application and service provider from that configuration.
- Middleware and endpoints are then mapped on the application.
- `app.Run()` starts the web host/Kestrel and waits until shutdown.

### Django mapping

`Program.cs` combines responsibilities that are spread across Django settings, URL configuration, middleware configuration, and WSGI/ASGI startup.

## Minimal APIs versus controllers

### Current decision

Use minimal APIs during framework ramp-up because hosting, routing, binding, and DI remain visible with little ceremony.

### Alternative

Controllers provide class-based organization, attributes, filters, and conventions. They are not inherently more production-ready. FlagShip may adopt controllers when feature organization benefits from them.

## Routing and model binding

### Route constraints

`/players/{id:int}` uses `:int` during endpoint selection. A non-integer segment does not match that endpoint, so an otherwise unmatched request receives 404. The handler does not execute.

### Query binding

Query values bind by name to typed handler parameters. If the endpoint matches but a supplied value such as `limit=abc` cannot convert to `int`, binding fails and the client receives 400.

### Interview distinction

- 404 in the route-constraint example: no endpoint matched.
- 400 in the query example: the endpoint matched, but client input could not be bound.

## HTTP response semantics

### JSON serialization

Returning a string produces `text/plain`. Returning an object produces a JSON representation with `application/json` under the default minimal-API behavior.

### Creating resources

`POST /players` returns `201 Created` because a new resource was created. `200 OK` only says the request succeeded and loses that more precise semantic.

The `Location` header identifies the URI of the created resource, such as `/players/1`, allowing a client to fetch or reference it without constructing the URI from undocumented assumptions.

Separate request and response DTOs prevent the external input contract from becoming the output contract accidentally.

## Current limitations

- Player IDs and representations are temporary.
- No persistence or service abstraction exists yet.
- Validation has not been introduced.
- These are deliberate Phase 1 sequencing choices, not final architecture.

## Dependency injection and service lifetimes

### Abstraction mapping

`AddScoped<IPlayerService, PlayerService>()` tells the container to supply a scoped `PlayerService` whenever a consumer requests `IPlayerService`.

Endpoints depend on `IPlayerService`, not `new PlayerService()`, because:

- the endpoint declares its dependency without selecting or constructing the implementation;
- the composition root owns implementation choice and lifetime;
- tests can substitute a fake implementation;
- constructor dependencies and disposal are handled by the container;
- a future EF Core-backed implementation can replace the temporary implementation without changing endpoint code.

This is dependency inversion in practice: high-level HTTP behavior depends on an abstraction rather than a concrete data-access implementation.

### Lifetime selection

- Transient: a new instance for every resolution.
- Scoped: one instance per DI scope; ASP.NET Core creates a scope per HTTP request.
- Singleton: one instance in the root provider for the application process lifetime.

Use "same instance" rather than "same response." The service lifetime controls object identity; it does not guarantee identical method output.

### Captive dependencies

A singleton must not directly capture a scoped service. The constructor would receive one scoped instance and retain it for the singleton's application lifetime, effectively promoting the scoped dependency.

This is especially dangerous with EF Core `DbContext`, which is normally scoped and not thread-safe. Capturing it can share tracked state across requests, cause concurrent-operation failures, grow the change tracker, and use resources beyond their intended lifetime.

The safe direction is for a shorter-lived service to depend on an equal- or longer-lived service. A scoped service may depend on a singleton; a singleton may not directly depend on a scoped service.

### Validation decision

Enable `ValidateScopes` and `ValidateOnBuild` so invalid dependency graphs fail during startup rather than becoming intermittent production bugs.

## Middleware and error handling

Middleware executes in registration order on the request path and unwinds in reverse order on the response path. Code before `await next(context)` observes the incoming request; code after it observes the completed downstream response.

Logging before awaiting the next component sees the response's default status code (normally 200) because routing and the endpoint have not produced the final result yet.

Centralized exception middleware converts unhandled exceptions into consistent HTTP 500 Problem Details responses. Production clients receive a safe error contract, while technical exception details remain in server logs. Normal 404 responses are not exceptions.

The request timer currently wraps the exception handler so it sees the converted 500 response. This ordering is intentional; it also means the exception handler does not wrap failures thrown by the timing middleware itself.

## Configuration and options

Use the options pattern instead of scattering string configuration keys throughout application code. `PlayerOptions` provides typed binding, centralized validation, DI integration, and easy test substitution.

- `IOptions<T>`: cached configuration suitable for values treated as stable for the process lifetime.
- `IOptionsSnapshot<T>`: scoped; recalculates once per request and can observe reloads between requests.
- `IOptionsMonitor<T>`: singleton-compatible current value with change notifications.

`ValidateOnStart` makes invalid application/deployment configuration fail fast during startup rather than failing on a later request.

## Input validation

Invalid client input is an expected client error, not an unhandled server exception. Return HTTP 400 with `ValidationProblem`; do not throw and accidentally classify it as 500.

.NET 10 Minimal APIs use `AddValidation` plus DataAnnotations to validate supported request models before the endpoint handler runs. Runtime configuration-driven rules cannot be passed directly into attribute constructor arguments, so the player-name maximum currently uses `IOptions<PlayerOptions>` and an explicit validation check.

Problem Details responses provide a stable error shape including status, field errors, and a trace identifier that can correlate a client report with server telemetry.
