using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using FlagShip.Api.Features.Leaderboards;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.Scores;

public sealed record SubmitScoreRequest([Range(0, 1_000_000_000)] long Score, [Required, MaxLength(32)] string Mode);

public static class ScoreEndpoints
{
    public static RouteGroupBuilder MapScoreEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/scores").RequireAuthorization().RequireRateLimiting("scores").WithTags("Scores");
        group.MapPost("/", async (SubmitScoreRequest request, HttpContext http, ApplicationDbContext db,
            TimeProvider clock, LeaderboardService leaderboards, CancellationToken ct) =>
        {
            if (!http.Request.Headers.TryGetValue("Idempotency-Key", out var key) || string.IsNullOrWhiteSpace(key))
                return Results.BadRequest(new { error = "Idempotency-Key header is required." });
            var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var normalizedKey = key.ToString().Trim();
            var existing = await db.Scores.AsNoTracking()
                .SingleOrDefaultAsync(x => x.UserId == userId && x.IdempotencyKey == normalizedKey, ct);
            if (existing is not null) return Results.Ok(ToResponse(existing, true));
            var score = new ScoreSubmission { UserId = userId, Score = request.Score,
                Mode = request.Mode.Trim().ToLowerInvariant(), IdempotencyKey = normalizedKey,
                SubmittedAt = clock.GetUtcNow() };
            db.Scores.Add(score);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                existing = await db.Scores.AsNoTracking().SingleAsync(
                    x => x.UserId == userId && x.IdempotencyKey == normalizedKey, ct);
                return Results.Ok(ToResponse(existing, true));
            }
            await leaderboards.RecordAsync(score.Mode, http.User.Identity?.Name ?? userId.ToString(), score.Score);
            return Results.Created($"/api/scores/{score.Id}", ToResponse(score, false));
        });
        return group;
    }

    private static object ToResponse(ScoreSubmission score, bool replayed) => new
    { score.Id, score.Score, score.Mode, score.SubmittedAt, Replayed = replayed };
}
