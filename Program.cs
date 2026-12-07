using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using FlagShip.Api.Domain;
using FlagShip.Api.Features.Admin;
using FlagShip.Api.Features.Analytics;
using FlagShip.Api.Features.Auth;
using FlagShip.Api.Features.Inventory;
using FlagShip.Api.Features.Leaderboards;
using FlagShip.Api.Features.Matchmaking;
using FlagShip.Api.Features.RemoteConfig;
using FlagShip.Api.Features.Scores;
using FlagShip.Api.Infrastructure;
using FlagShip.Api.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseDefaultServiceProvider(options => { options.ValidateScopes = true; options.ValidateOnBuild = true; });
builder.Host.UseSerilog((context, services, logger) => logger.ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services).Enrich.FromLogContext());
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddValidation();
builder.Services.AddOpenApi();
builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.SectionName)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")));
builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = false;
}).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<ApplicationDbContext>().AddSignInManager();

var jwt = builder.Configuration.GetRequiredSection(JwtOptions.SectionName).Get<JwtOptions>()!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer,
        ValidateAudience = true, ValidAudience = jwt.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimTypes.Name, RoleClaimType = ClaimTypes.Role
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("scores", context => RateLimitPartition.GetTokenBucketLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new TokenBucketRateLimiterOptions { TokenLimit = 10, TokensPerPeriod = 10,
            ReplenishmentPeriod = TimeSpan.FromMinutes(1), AutoReplenishment = true, QueueLimit = 0 }));
});
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<LeaderboardService>();
builder.Services.AddSingleton<RedisMatchmakingQueue>();
builder.Services.AddHostedService<AnalyticsRollupWorker>();
builder.Services.AddHostedService<MatchmakingWorker>();

var app = builder.Build();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi();
app.MapGet("/health", async (ApplicationDbContext db, CancellationToken ct) =>
{
    var database = await db.Database.CanConnectAsync(ct);
    return database ? Results.Ok(new { status = "healthy", database = "connected" })
        : Results.Json(new { status = "degraded", database = "unavailable" }, statusCode: 503);
}).WithTags("Operations");
app.MapAuthEndpoints();
app.MapScoreEndpoints();
app.MapLeaderboardEndpoints();
app.MapInventoryEndpoints();
app.MapRemoteConfigEndpoints();
app.MapAnalyticsEndpoints();
app.MapMatchmakingEndpoints();
app.MapAdminEndpoints();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    foreach (var role in new[] { "Player", "Admin" })
        if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole<Guid>(role));
}

await app.RunAsync();

public partial class Program;
