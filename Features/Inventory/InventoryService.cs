using System.Data;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.Inventory;

public sealed record SpendRequest(string ItemKey, int Quantity, long Cost, long? ExpectedVersion, string Strategy = "optimistic");
public sealed record WalletResponse(long Balance, long Version, string ItemKey, int Quantity);

public sealed class InventoryService(ApplicationDbContext db)
{
    public async Task<(WalletResponse? Value, string? Error)> SpendAsync(
        Guid userId, SpendRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(
            request.Strategy.Equals("pessimistic", StringComparison.OrdinalIgnoreCase)
                ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted, ct);

        IQueryable<PlayerWallet> query = db.PlayerWallets.Include(x => x.Items);
        if (request.Strategy.Equals("pessimistic", StringComparison.OrdinalIgnoreCase) &&
            db.Database.IsNpgsql())
            query = db.PlayerWallets.FromSqlInterpolated(
                $"SELECT * FROM \"PlayerWallets\" WHERE \"UserId\" = {userId} FOR UPDATE").Include(x => x.Items);

        var wallet = await query.SingleAsync(x => x.UserId == userId, ct);
        if (request.Strategy.Equals("optimistic", StringComparison.OrdinalIgnoreCase) &&
            request.ExpectedVersion is not null && wallet.Version != request.ExpectedVersion)
            return (null, "version_conflict");
        if (request.Cost < 0 || request.Quantity <= 0 || wallet.SoftCurrency < request.Cost)
            return (null, "insufficient_funds_or_invalid_request");

        wallet.SoftCurrency -= request.Cost;
        wallet.Version++;
        var item = wallet.Items.SingleOrDefault(x => x.ItemKey == request.ItemKey);
        if (item is null)
        {
            item = new InventoryItem { UserId = userId, ItemKey = request.ItemKey, Quantity = 0 };
            wallet.Items.Add(item);
        }
        item.Quantity += request.Quantity;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { await transaction.RollbackAsync(ct); return (null, "version_conflict"); }
        await transaction.CommitAsync(ct);
        return (new WalletResponse(wallet.SoftCurrency, wallet.Version, item.ItemKey, item.Quantity), null);
    }
}
