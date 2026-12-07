using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FlagShip.Api.Features.Auth;
using FlagShip.Api.Features.Inventory;
using FlagShip.Api.Features.Scores;
using FlagShip.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FlagShip.Api.Tests;

public sealed class ApiFlowTests : IClassFixture<FlagShipFactory>
{
    private readonly FlagShipFactory _factory;
    public ApiFlowTests(FlagShipFactory factory) => _factory = factory;

    [Fact]
    public async Task Register_stores_only_hashed_refresh_token_and_rotation_rejects_reuse()
    {
        var client = _factory.CreateClient();
        var tokens = await RegisterAsync(client, $"auth-{Guid.NewGuid():N}@example.com");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = Assert.Single(db.RefreshTokens.Where(x => x.TokenHash == TokenService.Hash(tokens.RefreshToken)));
            Assert.DoesNotContain(tokens.RefreshToken, stored.TokenHash);
        }

        var rotatedResponse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, rotatedResponse.StatusCode);
        var replay = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    [Fact]
    public async Task Score_submission_is_idempotent()
    {
        var client = _factory.CreateClient();
        var tokens = await RegisterAsync(client, $"score-{Guid.NewGuid():N}@example.com");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        var first = await client.PostAsJsonAsync("/api/scores", new SubmitScoreRequest(1234, "classic"));
        var second = await client.PostAsJsonAsync("/api/scores", new SubmitScoreRequest(1234, "classic"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var json = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("replayed").GetBoolean());
    }

    [Fact]
    public async Task Optimistic_wallet_concurrency_allows_exactly_one_spend()
    {
        var client = _factory.CreateClient();
        var tokens = await RegisterAsync(client, $"wallet-{Guid.NewGuid():N}@example.com");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var request = new SpendRequest("sword", 1, 750, 1, "optimistic");

        var results = await Task.WhenAll(
            client.PostAsJsonAsync("/api/inventory/spend", request),
            client.PostAsJsonAsync("/api/inventory/spend", request));

        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
    }

    private static async Task<TokenResponse> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Password123", "Test Player"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }
}
