using System.Security.Claims;

namespace FlagShip.Api.Features.Inventory;

public static class InventoryEndpoints
{
    public static RouteGroupBuilder MapInventoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/inventory").RequireAuthorization().WithTags("Inventory");
        group.MapPost("/spend", async (SpendRequest request, HttpContext http,
            InventoryService service, CancellationToken ct) =>
        {
            var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var result = await service.SpendAsync(userId, request, ct);
            return result.Error switch
            {
                null => Results.Ok(result.Value),
                "version_conflict" => Results.Conflict(new { error = result.Error }),
                _ => Results.BadRequest(new { error = result.Error })
            };
        });
        return group;
    }
}
