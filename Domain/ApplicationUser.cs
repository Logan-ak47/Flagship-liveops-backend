using Microsoft.AspNetCore.Identity;

namespace FlagShip.Api.Domain;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public required string DisplayName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public PlayerWallet Wallet { get; set; } = null!;
}
