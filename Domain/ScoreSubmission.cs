namespace FlagShip.Api.Domain;

public sealed class ScoreSubmission
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public required string Mode { get; set; }
    public long Score { get; set; }
    public required string IdempotencyKey { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
}
