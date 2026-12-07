using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.Analytics;

public sealed class AnalyticsRollupWorker(IServiceScopeFactory scopes, ILogger<AnalyticsRollupWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RollupAsync(stoppingToken); }
            catch (Exception ex) { logger.LogError(ex, "Analytics rollup failed"); }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }

    private async Task RollupAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var end = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour), TimeSpan.Zero);
        var start = end.AddHours(-1);
        var counts = await db.AnalyticsEvents.AsNoTracking().Where(x => x.OccurredAt >= start && x.OccurredAt < end)
            .GroupBy(x => x.EventName).Select(g => new { Name = g.Key, Count = g.LongCount() }).ToListAsync(ct);
        foreach (var row in counts)
        {
            var rollup = await db.AnalyticsRollups.SingleOrDefaultAsync(x => x.EventName == row.Name &&
                x.BucketStart == start && x.BucketSize == "hour", ct);
            if (rollup is null) db.AnalyticsRollups.Add(new AnalyticsRollup { EventName = row.Name,
                BucketStart = start, BucketSize = "hour", Count = row.Count });
            else rollup.Count = row.Count;
        }
        await db.SaveChangesAsync(ct);
    }
}
