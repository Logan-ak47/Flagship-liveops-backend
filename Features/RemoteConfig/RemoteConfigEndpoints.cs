using System.Security.Cryptography;
using System.Text;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.RemoteConfig;

public sealed record PublishConfigRequest(string Key, string Json);

public static class RemoteConfigEndpoints
{
    public static RouteGroupBuilder MapRemoteConfigEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/config").WithTags("Remote Config");
        group.MapGet("/{key}", async (string key, HttpContext http, ApplicationDbContext db, CancellationToken ct) =>
        {
            var config = await db.RemoteConfigs.AsNoTracking().Where(x => x.Key == key && x.IsActive)
                .OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
            if (config is null) return Results.NotFound();
            if (http.Request.Headers.IfNoneMatch.Any(x => x == config.ETag)) return Results.StatusCode(304);
            http.Response.Headers.ETag = config.ETag;
            http.Response.Headers.CacheControl = "public,max-age=60,must-revalidate";
            return Results.Content(config.Json, "application/json", Encoding.UTF8);
        });
        group.MapPost("/", async (PublishConfigRequest request, ApplicationDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            var previous = await db.RemoteConfigs.Where(x => x.Key == request.Key && x.IsActive).ToListAsync(ct);
            foreach (var entry in previous) entry.IsActive = false;
            var version = (await db.RemoteConfigs.Where(x => x.Key == request.Key)
                .MaxAsync(x => (int?)x.Version, ct) ?? 0) + 1;
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Json)))[..16];
            var document = new RemoteConfigDocument { Key = request.Key, Json = request.Json,
                Version = version, IsActive = true, ETag = $"\"{version}-{hash}\"", UpdatedAt = clock.GetUtcNow() };
            db.RemoteConfigs.Add(document);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/config/{request.Key}", new { document.Key, document.Version, document.ETag });
        }).RequireAuthorization(policy => policy.RequireRole("Admin"));
        return group;
    }
}
