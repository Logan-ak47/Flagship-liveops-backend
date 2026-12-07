using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;

namespace FlagShip.Api.Features.Auth;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/auth").WithTags("Authentication");
        group.MapPost("/register", async (RegisterRequest request, UserManager<ApplicationUser> users,
            ApplicationDbContext db, TokenService tokens, TimeProvider clock, CancellationToken ct) =>
        {
            var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = request.Email,
                Email = request.Email, DisplayName = request.DisplayName.Trim(), CreatedAt = clock.GetUtcNow() };
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded) return Results.ValidationProblem(result.Errors.GroupBy(x => x.Code)
                .ToDictionary(x => x.Key, x => x.Select(e => e.Description).ToArray()));
            db.PlayerWallets.Add(new PlayerWallet { UserId = user.Id, SoftCurrency = 1_000, Version = 1 });
            await db.SaveChangesAsync(ct);
            await users.AddToRoleAsync(user, "Player");
            return Results.Ok(await tokens.IssueAsync(user, null, ct));
        });
        group.MapPost("/login", async (LoginRequest request, UserManager<ApplicationUser> users,
            TokenService tokens, CancellationToken ct) =>
        {
            var user = await users.FindByEmailAsync(request.Email);
            if (user is null || !await users.CheckPasswordAsync(user, request.Password)) return Results.Unauthorized();
            return Results.Ok(await tokens.IssueAsync(user, null, ct));
        });
        group.MapPost("/refresh", async (RefreshRequest request, TokenService tokens, CancellationToken ct) =>
        {
            var response = await tokens.RotateAsync(request.RefreshToken, ct);
            return response is null ? Results.Unauthorized() : Results.Ok(response);
        });
        return group;
    }
}
