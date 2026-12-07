using FlagShip.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FlagShip.Api.Features.Admin;

public static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole("Admin")).WithTags("Admin");
        group.MapGet("/players", async (int? page, int? pageSize, string? search,
            ApplicationDbContext db, CancellationToken ct) =>
        {
            var size = Math.Clamp(pageSize ?? 25, 1, 100); var number = Math.Max(page ?? 1, 1);
            var query = db.Users.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.DisplayName.Contains(search));
            var total = await query.CountAsync(ct);
            var rows = await query.OrderBy(x => x.CreatedAt).Skip((number - 1) * size).Take(size)
                .Select(x => new { x.Id, x.DisplayName, x.Email, x.CreatedAt,
                    Balance = x.Wallet.SoftCurrency, ItemCount = x.Wallet.Items.Count }).ToListAsync(ct);
            return Results.Ok(new { page = number, pageSize = size, total, rows });
        });
        group.MapGet("/analytics", async (ApplicationDbContext db, CancellationToken ct) =>
            Results.Ok(await db.AnalyticsRollups.AsNoTracking().OrderByDescending(x => x.BucketStart)
                .Take(500).ToListAsync(ct)));
        return group;
    }
}
