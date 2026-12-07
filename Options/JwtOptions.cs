using System.ComponentModel.DataAnnotations;

namespace FlagShip.Api.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    [Required] public required string Issuer { get; init; }
    [Required] public required string Audience { get; init; }
    [Required, MinLength(32)] public required string SigningKey { get; init; }
    [Range(1, 60)] public int AccessTokenMinutes { get; init; } = 15;
    [Range(1, 90)] public int RefreshTokenDays { get; init; } = 30;
}
