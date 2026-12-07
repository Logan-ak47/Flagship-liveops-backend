using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;

namespace FlagShip.Api.Features.Analytics;

public sealed record AnalyticsEventRequest([Required, MaxLength(80)] string Name,
    DateTimeOffset OccurredAt, JsonElement Payload);

public static class AnalyticsEndpoints
{
    public static RouteGroupBuilder MapAnalyticsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/analytics").RequireAuthorization().WithTags("Analytics");
        group.MapPost("/events", async (IReadOnlyList<AnalyticsEventRequest> events, HttpContext http,
            ApplicationDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            if (events.Count is 0 or > 500) return Results.BadRequest(new { error = "Batch size must be 1-500." });
            var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var received = clock.GetUtcNow();
            db.AnalyticsEvents.AddRange(events.Select(x => new AnalyticsEvent { UserId = userId,
                EventName = x.Name, OccurredAt = x.OccurredAt, ReceivedAt = received,
                PayloadJson = x.Payload.GetRawText() }));
            await db.SaveChangesAsync(ct);
            return Results.Accepted(value: new { accepted = events.Count });
        });
        return group;
    }
}
