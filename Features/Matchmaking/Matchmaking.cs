using System.Security.Claims;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.Matchmaking;

public static class MatchmakingEndpoints
{
    public static RouteGroupBuilder MapMatchmakingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/matchmaking").RequireAuthorization().WithTags("Matchmaking");
        group.MapPost("/queue", async (int rating, HttpContext http, ApplicationDbContext db,
            TimeProvider clock, RedisMatchmakingQueue queue, CancellationToken ct) =>
        {
            var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var active = await db.MatchmakingTickets.FirstOrDefaultAsync(x => x.UserId == userId &&
                x.Status == MatchmakingStatus.Queued, ct);
            if (active is not null) return Results.Ok(active);
            var ticket = new MatchmakingTicket { Id = Guid.NewGuid(), UserId = userId,
                Rating = rating, Status = MatchmakingStatus.Queued, CreatedAt = clock.GetUtcNow() };
            db.MatchmakingTickets.Add(ticket); await db.SaveChangesAsync(ct);
            await queue.EnqueueAsync(ticket);
            return Results.Accepted($"/api/matchmaking/tickets/{ticket.Id}", ticket);
        });
        group.MapGet("/tickets/{id:guid}", async (Guid id, HttpContext http,
            ApplicationDbContext db, CancellationToken ct) =>
        {
            var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return await db.MatchmakingTickets.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == id && x.UserId == userId, ct) is { } ticket ? Results.Ok(ticket) : Results.NotFound();
        });
        return group;
    }
}

public sealed class MatchmakingWorker(IServiceScopeFactory scopes, TimeProvider clock, RedisMatchmakingQueue queue,
    ILogger<MatchmakingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var queuedIds = await queue.GetQueuedIdsAsync(100);
                var query = db.MatchmakingTickets.Where(x => x.Status == MatchmakingStatus.Queued);
                if (queuedIds is not null) query = query.Where(x => queuedIds.Contains(x.Id));
                var queued = await query.OrderBy(x => x.Rating).ThenBy(x => x.CreatedAt)
                    .Take(100).ToListAsync(stoppingToken);
                var matchedIds = new List<Guid>();
                for (var i = 0; i + 1 < queued.Count; i += 2)
                {
                    if (Math.Abs(queued[i].Rating - queued[i + 1].Rating) > 200) continue;
                    var matchId = Guid.NewGuid();
                    foreach (var ticket in new[] { queued[i], queued[i + 1] })
                    { ticket.Status = MatchmakingStatus.Matched; ticket.MatchId = matchId;
                        ticket.MatchedAt = clock.GetUtcNow(); matchedIds.Add(ticket.Id); }
                }
                await db.SaveChangesAsync(stoppingToken);
                await queue.RemoveAsync(matchedIds);
            }
            catch (Exception ex) { logger.LogError(ex, "Matchmaking iteration failed"); }
        }
    }
}
