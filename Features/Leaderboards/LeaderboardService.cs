using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace FlagShip.Api.Features.Leaderboards;

public sealed record LeaderboardEntry(int Rank, string Player, long Score);

public sealed class LeaderboardService(ApplicationDbContext db, IConfiguration config, ILogger<LeaderboardService> logger)
{
    public async Task RecordAsync(string mode, string playerName, long score)
    {
        var connection = config.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(connection)) return;
        try
        {
            using var redis = await ConnectionMultiplexer.ConnectAsync(connection);
            var database = redis.GetDatabase();
            const string updateMaximum = "local current=redis.call('ZSCORE',KEYS[1],ARGV[1]); " +
                "if (not current) or (tonumber(ARGV[2]) > tonumber(current)) then " +
                "return redis.call('ZADD',KEYS[1],ARGV[2],ARGV[1]) else return 0 end";
            foreach (var period in new[] { "daily", "weekly", "all" })
                await database.ScriptEvaluateAsync(updateMaximum,
                    [$"leaderboard:{mode}:{period}"], [playerName, score]);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Could not update Redis leaderboard; PostgreSQL remains authoritative"); }
    }

    public async Task<IReadOnlyList<LeaderboardEntry>> GetAsync(string mode, string period, int take, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var from = period.ToLowerInvariant() switch
        {
            "daily" => new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero),
            "weekly" => new DateTimeOffset(now.UtcDateTime.Date.AddDays(-((int)now.DayOfWeek + 6) % 7), TimeSpan.Zero),
            "all" => DateTimeOffset.MinValue,
            _ => throw new ArgumentOutOfRangeException(nameof(period), "Use daily, weekly, or all.")
        };
        try
        {
            var connection = config.GetConnectionString("Redis");
            if (!string.IsNullOrWhiteSpace(connection))
            {
                using var redis = await ConnectionMultiplexer.ConnectAsync(connection);
                var entries = await redis.GetDatabase().SortedSetRangeByRankWithScoresAsync(
                    $"leaderboard:{mode}:{period}", 0, take - 1, Order.Descending);
                if (entries.Length > 0)
                    return entries.Select((x, i) => new LeaderboardEntry(i + 1, x.Element!, (long)x.Score)).ToList();
            }
        }
        catch (Exception ex) { logger.LogWarning(ex, "Redis unavailable; falling back to PostgreSQL"); }
        var rows = await db.Scores.AsNoTracking().Where(x => x.Mode == mode && x.SubmittedAt >= from)
            .GroupBy(x => x.UserId).Select(g => new { UserId = g.Key, Score = g.Max(x => x.Score) })
            .OrderByDescending(x => x.Score).Take(take)
            .Join(db.Users, x => x.UserId, u => u.Id, (x, u) => new { u.DisplayName, x.Score }).ToListAsync(ct);
        return rows.Select((x, i) => new LeaderboardEntry(i + 1, x.DisplayName, x.Score)).ToList();
    }
}
