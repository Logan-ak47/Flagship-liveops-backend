namespace FlagShip.Api.Domain;

public sealed class RemoteConfigDocument
{
    public long Id { get; set; }
    public required string Key { get; set; }
    public int Version { get; set; }
    public required string Json { get; set; }
    public required string ETag { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AnalyticsEvent
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public required string EventName { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public required string PayloadJson { get; set; }
}

public sealed class AnalyticsRollup
{
    public long Id { get; set; }
    public required string EventName { get; set; }
    public DateTimeOffset BucketStart { get; set; }
    public required string BucketSize { get; set; }
    public long Count { get; set; }
}

public enum MatchmakingStatus { Queued, Matched, Cancelled }

public sealed class MatchmakingTicket
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public int Rating { get; set; }
    public MatchmakingStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? MatchId { get; set; }
    public DateTimeOffset? MatchedAt { get; set; }
}
