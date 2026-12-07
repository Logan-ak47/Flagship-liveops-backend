using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FlagShip.Api.Domain;
using FlagShip.Api.Infrastructure;
using FlagShip.Api.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace FlagShip.Api.Features.Auth;

public sealed class TokenService(ApplicationDbContext db, UserManager<ApplicationUser> userManager,
    IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JwtOptions _options = options.Value;

    public async Task<TokenResponse> IssueAsync(ApplicationUser user, Guid? familyId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(_options.AccessTokenMinutes);
        var roles = await userManager.GetRolesAsync(user);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.DisplayName)
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(_options.SigningKey)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_options.Issuer, _options.Audience, claims,
            now.UtcDateTime, expires.UtcDateTime, credentials);
        var rawRefreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = Hash(rawRefreshToken),
            FamilyId = familyId ?? Guid.NewGuid(), CreatedAt = now,
            ExpiresAt = now.AddDays(_options.RefreshTokenDays)
        });
        await db.SaveChangesAsync(ct);
        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(jwt), rawRefreshToken, expires);
    }

    public async Task<TokenResponse?> RotateAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var token = await db.RefreshTokens.Include(x => x.User).SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (token is null) return null;
        var now = clock.GetUtcNow();
        if (token.RevokedAt is not null)
        {
            token.ReuseDetectedAt = now;
            var family = await db.RefreshTokens.Where(x => x.UserId == token.UserId &&
                x.FamilyId == token.FamilyId && x.RevokedAt == null).ToListAsync(ct);
            foreach (var member in family) member.RevokedAt = now;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return null;
        }
        if (token.ExpiresAt <= now) return null;
        token.RevokedAt = now;
        var response = await IssueAsync(token.User, token.FamilyId, ct);
        token.ReplacedByTokenHash = Hash(response.RefreshToken);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return response;
    }

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
