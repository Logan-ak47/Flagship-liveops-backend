using FlagShip.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Infrastructure;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PlayerWallet> PlayerWallets => Set<PlayerWallet>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<ScoreSubmission> Scores => Set<ScoreSubmission>();
    public DbSet<RemoteConfigDocument> RemoteConfigs => Set<RemoteConfigDocument>();
    public DbSet<AnalyticsEvent> AnalyticsEvents => Set<AnalyticsEvent>();
    public DbSet<AnalyticsRollup> AnalyticsRollups => Set<AnalyticsRollup>();
    public DbSet<MatchmakingTicket> MatchmakingTickets => Set<MatchmakingTicket>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<ApplicationUser>().Property(x => x.DisplayName).HasMaxLength(40);
        builder.Entity<ApplicationUser>().HasOne(x => x.Wallet).WithOne(x => x.User)
            .HasForeignKey<PlayerWallet>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PlayerWallet>().HasKey(x => x.UserId);
        builder.Entity<PlayerWallet>().Property(x => x.Version).IsConcurrencyToken();
        builder.Entity<InventoryItem>().HasIndex(x => new { x.UserId, x.ItemKey }).IsUnique();
        builder.Entity<InventoryItem>().Property(x => x.ItemKey).HasMaxLength(80);
        builder.Entity<RefreshToken>().HasIndex(x => x.TokenHash).IsUnique();
        builder.Entity<RefreshToken>().HasIndex(x => new { x.UserId, x.FamilyId });
        builder.Entity<RefreshToken>().Property(x => x.TokenHash).HasMaxLength(64);
        builder.Entity<ScoreSubmission>().HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
        builder.Entity<ScoreSubmission>().HasIndex(x => new { x.Mode, x.SubmittedAt, x.Score });
        builder.Entity<ScoreSubmission>().Property(x => x.Mode).HasMaxLength(32);
        builder.Entity<ScoreSubmission>().Property(x => x.IdempotencyKey).HasMaxLength(100);
        builder.Entity<RemoteConfigDocument>().HasIndex(x => new { x.Key, x.Version }).IsUnique();
        builder.Entity<RemoteConfigDocument>().HasIndex(x => new { x.Key, x.IsActive });
        builder.Entity<AnalyticsEvent>().HasIndex(x => new { x.EventName, x.OccurredAt });
        builder.Entity<AnalyticsRollup>().HasIndex(x => new { x.EventName, x.BucketStart, x.BucketSize }).IsUnique();
        builder.Entity<MatchmakingTicket>().HasIndex(x => new { x.Status, x.Rating, x.CreatedAt });
    }
}
