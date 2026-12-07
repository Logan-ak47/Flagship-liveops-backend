using FlagShip.Api.Domain;
using StackExchange.Redis;

namespace FlagShip.Api.Features.Matchmaking;

public sealed class RedisMatchmakingQueue
{
    private const string QueueKey = "matchmaking:queue";
    private readonly Lazy<Task<ConnectionMultiplexer>> _connection;
    private readonly ILogger<RedisMatchmakingQueue> _logger;

    public RedisMatchmakingQueue(IConfiguration config, ILogger<RedisMatchmakingQueue> logger)
    {
        _logger = logger;
        var connectionString = config.GetConnectionString("Redis") ?? "localhost:6379,abortConnect=false";
        _connection = new(() => ConnectionMultiplexer.ConnectAsync(connectionString));
    }

    public async Task EnqueueAsync(MatchmakingTicket ticket)
    {
        try { await (await _connection.Value).GetDatabase().SortedSetAddAsync(QueueKey, ticket.Id.ToString(), ticket.Rating); }
        catch (Exception ex) { _logger.LogWarning(ex, "Redis enqueue failed; durable PostgreSQL queue remains available"); }
    }

    public async Task<IReadOnlyList<Guid>?> GetQueuedIdsAsync(int take)
    {
        try
        {
            var values = await (await _connection.Value).GetDatabase()
                .SortedSetRangeByRankAsync(QueueKey, 0, take - 1);
            return values.Select(x => Guid.TryParse(x.ToString(), out var id) ? id : Guid.Empty)
                .Where(x => x != Guid.Empty).ToList();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Redis queue unavailable; using PostgreSQL fallback"); return null; }
    }

    public async Task RemoveAsync(IEnumerable<Guid> ticketIds)
    {
        try
        {
            var values = ticketIds.Select(x => (RedisValue)x.ToString()).ToArray();
            await (await _connection.Value).GetDatabase().SortedSetRemoveAsync(QueueKey, values);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Redis dequeue failed; matched PostgreSQL rows prevent rematching"); }
    }
}
