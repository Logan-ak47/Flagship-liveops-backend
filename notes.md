# .NET Backend Ramp-Up Notes

This is the practical learning notebook for the ramp-up. Update it as concepts are completed. It focuses on behavior to remember, mistakes encountered, and interview-ready explanations.

## 1. ASP.NET Core application lifecycle

```csharp
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// Configure middleware and map endpoints here.

app.Run();
```

- `CreateBuilder(args)` prepares configuration, logging, hosting, and the dependency-injection service collection.
- Register services in `builder.Services` before calling `Build()`.
- `Build()` creates the application and its service provider from the completed registrations.
- After building, configure the HTTP pipeline and map endpoints.
- `Run()` starts the web server (Kestrel) and waits until shutdown.

Interview wording: `Program.cs` is the application's **composition root** because it wires abstractions to concrete implementations and assembles the application.

## 2. Minimal API routing

Use method-specific mappings to make the HTTP contract explicit:

- `MapGet` reads a resource.
- `MapPost` creates or submits something.
- `MapPut` generally replaces a resource.
- `MapPatch` partially updates a resource.
- `MapDelete` removes a resource.

### Route parameters

```text
/players/{id:int}
```

- `{id}` captures a route value.
- `:int` is a route constraint used during endpoint selection.
- `/players/24` matches and binds `24` to an `int id` handler parameter.
- `/players/not-a-number` does not match the constrained endpoint, so the result is 404.

### Query parameters

Query values bind by parameter name:

```text
/players/search?name=Ada&limit=5
```

- `string? name` allows the value to be absent.
- `int limit = 10` supplies 10 when the value is absent.
- `int? limit` means nullable; it does not automatically mean a default of 10.
- If the route matches but `limit=abc` cannot bind to `int`, the result is 400.

Key distinction:

- 404 in the constrained-route example: no endpoint matched.
- 400 in the query example: the endpoint matched, but client input could not be converted.

## 3. Request and response bodies

- A complex handler parameter can be inferred as a JSON request body.
- Returning a string produces `text/plain`.
- Returning an object produces JSON with `application/json` under the default minimal-API behavior.
- Separate request and response DTOs so the input contract does not accidentally become the output contract.

### Creating a resource

- Prefer `201 Created` when a POST creates a resource.
- `200 OK` only communicates general success.
- The `Location` header identifies the new resource's canonical URI, allowing the client to retrieve it without guessing URL construction rules.

## 4. Dependency injection

Registration syntax:

```csharp
builder.Services.AddTransient<IInstanceProbe, InstanceProbe>();
```

Read it as: when a consumer requests `IInstanceProbe`, construct an `InstanceProbe` using the transient lifetime.

Consumers request the abstraction (`IInstanceProbe`), while the composition root selects the implementation (`InstanceProbe`). Registering the interface mapping does not automatically register the concrete class as a separately resolvable service.

### Lifetime behavior observed

| Lifetime | Same instance for two resolutions in one request? | Same across requests? |
|---|---:|---:|
| Transient | No | No |
| Scoped | Yes | No |
| Singleton | Yes | Yes |

#### Transient

- A new instance is created for every resolution.
- Two parameters of the same transient service type in one handler receive different objects.

#### Scoped

- ASP.NET Core normally creates one DI scope per HTTP request.
- The first resolution creates the scoped instance.
- Further resolutions within that request reuse it.
- The next request receives a new scope and instance.
- Background work does not automatically have an HTTP request scope; it must create a scope explicitly when needed.

#### Singleton

- One instance exists in the root service provider for the application process's lifetime.
- All requests can access it concurrently, so mutable singleton state must be thread-safe.
- A singleton is not global across deployment replicas. Three application containers have three singleton instances.
- Cross-instance shared state belongs in an external system such as PostgreSQL or Redis.

### Binding mistake encountered

The endpoint requested both `InstanceProbe` and `IInstanceProbe`, but only this mapping existed:

```csharp
AddTransient<IInstanceProbe, InstanceProbe>()
```

ASP.NET Core resolved the interface parameter from services. It did not recognize the unregistered concrete parameter as a service, so minimal-API inference treated that complex parameter as a request body and endpoint creation failed.

The intended design is for both consumers to request `IInstanceProbe`.

## 5. Useful terminology

- **Class:** a type definition.
- **Instance:** an object constructed from a class.
- **Service registration:** instructions telling the DI container how to resolve a type.
- **Resolution:** asking the container for a service instance.
- **Scope:** a boundary that owns and reuses scoped instances, then disposes them together.
- **Composition root:** the application location where dependencies are registered and wired.
- **Kestrel:** ASP.NET Core's cross-platform web server.

## 6. Current project limitations

- Player endpoints still return temporary data.
- Player creation is not persisted.
- Validation has not been introduced.
- The instance probe exists only to demonstrate DI lifetime behavior.
- EF Core comes later; do not add database concerns during the DI lesson.

## Next concept

Middleware ordering, centralized error handling, configuration, options, and input validation.

## 7. Player service extraction

Player behavior was moved from endpoint lambdas into:

- `IPlayerService`: the contract consumed by HTTP handlers.
- `PlayerService`: the current temporary implementation.
- `PlayerResponse`: the shared output model.

The scoped registration is:

```csharp
builder.Services.AddScoped<IPlayerService, PlayerService>();
```

The left side is what consumers request. The right side is what the composition root chooses to construct. The lifetime belongs to the registration.

Endpoints should not call `new PlayerService()` because that would:

- couple HTTP code to the concrete implementation;
- bypass the configured lifetime;
- force the endpoint to construct the implementation's future dependencies;
- make test substitution harder;
- move composition decisions out of the composition root.

An endpoint can mix binding sources. For example, `id` may come from the route while `IPlayerService` comes from DI; a request DTO may come from JSON while the service still comes from DI.

## 8. Captive dependency experiment

The deliberately invalid graph was:

```text
PlayerSummaryService (singleton)
└── IPlayerService (scoped)
```

The container rejected it with `Cannot consume scoped service ... from singleton ...` after scope/build validation was enabled.

The problem is not merely disposal. The singleton retains one scoped instance beyond its request boundary and may expose it to every concurrent request. With an EF Core `DbContext`, this can cause shared tracked state, concurrent-operation exceptions, memory growth, and use beyond the intended unit of work.

It was repaired as:

```text
PlayerSummaryService (scoped)
└── IPlayerService (scoped)
```

Both services then live and are disposed within the same request scope.

### Interview rule of thumb

- Shorter-lived depending on longer-lived: normally valid.
- Longer-lived capturing shorter-lived: invalid or requires an explicit scope/factory design.
- Always examine the entire dependency graph, not only the top-level registration.

## 9. Middleware execution

Middleware wraps the remainder of the pipeline:

```text
Request
  -> Middleware A before next
    -> Middleware B before next
      -> Endpoint
    <- Middleware B after next
  <- Middleware A after next
Response
```

Code before `await next(context)` runs before downstream routing/endpoints. Code after it runs while the response unwinds. Logging before awaiting the next component records almost no elapsed work and may see the default 200 instead of the final 404 or 500.

The custom request timer starts before `next`, awaits downstream work, then logs the final status and elapsed downstream time with structured message-template properties.

## 10. Centralized exception handling

`AddProblemDetails` registers standardized problem response writing. `UseExceptionHandler` catches unhandled downstream exceptions and returns a safe HTTP 500 Problem Details document.

- Production responses should not disclose exception messages, stack traces, file paths, SQL, or secrets.
- Technical details belong in server logs.
- A 404 is a normal HTTP result, not an exception.
- Invalid client input should normally be 400, not an exception converted to 500.

The timer wraps the exception handler in this learning project so the timer observes the exception handler's final 500 response.

## 11. Strongly typed configuration

`WebApplication.CreateBuilder(args)` loads configuration providers. `PlayerOptions` is bound from the `PlayerRules` section in `appsettings.json`.

Options validation checks that `MaxNameLength` is between 1 and 100. `ValidateOnStart` makes invalid deployment configuration stop application startup.

- `IOptions<T>`: stable/cached value.
- `IOptionsSnapshot<T>`: one value per request, capable of seeing reloads between requests.
- `IOptionsMonitor<T>`: singleton-compatible `CurrentValue` and change callbacks.

Do not commit production secrets to `appsettings.json`. Deployment secrets should come from appropriate secret stores or environment configuration.

## 12. Request validation

`AddValidation` enables .NET 10 Minimal API validation. DataAnnotations on `CreatePlayerRequest` run before the endpoint handler. A missing or empty required name returns HTTP 400 with `application/problem+json`.

The configured maximum name length is a runtime value and therefore cannot be supplied as a normal compile-time attribute argument. The endpoint reads `IOptions<PlayerOptions>` and returns `Results.ValidationProblem` when the name is too long.

Error classification:

- Unhandled application failure: 500; log technical details and return safe Problem Details.
- Invalid client request: normally 400 with field errors.
- Invalid application configuration: fail startup through options validation.
