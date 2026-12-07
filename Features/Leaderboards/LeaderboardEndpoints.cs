namespace FlagShip.Api.Features.Leaderboards;

public static class LeaderboardEndpoints
{
    public static RouteGroupBuilder MapLeaderboardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/leaderboards").WithTags("Leaderboards");
        group.MapGet("/{mode}/{period}", async (string mode, string period, int? take,
            LeaderboardService service, CancellationToken ct) => Results.Ok(await service.GetAsync(
                mode.ToLowerInvariant(), period, Math.Clamp(take ?? 50, 1, 100), ct)));
        return group;
    }
}
