using System.ComponentModel.DataAnnotations;

namespace FlagShip.Api.Domain;

public sealed class PlayerWallet
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public long SoftCurrency { get; set; }
    [ConcurrencyCheck] public long Version { get; set; }
    public ICollection<InventoryItem> Items { get; set; } = [];
}

public sealed class InventoryItem
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public PlayerWallet Wallet { get; set; } = null!;
    public required string ItemKey { get; set; }
    public int Quantity { get; set; }
}
