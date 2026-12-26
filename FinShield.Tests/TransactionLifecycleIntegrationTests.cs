using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinShield.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinShield.Tests;

public class TransactionLifecycleIntegrationTests
{
    private static void Authenticate(HttpClient client) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", ApiIntegrationToken.Create(1, "user@example.com", "User"));

    [Fact]
    public async Task Create_PersistsTransactionUnderAuthenticatedUser()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.PostAsJsonAsync("/api/transactions", Request());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();
        var saved = Assert.Single(db.Transactions.Where(t => t.UserId == 1 && t.Category == "Integration test"));
        Assert.Equal(175.25m, saved.Amount);
        Assert.Equal("Expense", saved.Type.ToString());
    }

    [Fact]
    public async Task Create_WithInvalidAmount_ReturnsBadRequest()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.PostAsJsonAsync("/api/transactions", Request(0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_OwnTransaction_PersistsChanges()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.PutAsJsonAsync("/api/transactions/100", Request(300, "Updated category"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();
        var saved = await db.Transactions.FindAsync(100);
        Assert.NotNull(saved);
        Assert.Equal(300m, saved.Amount);
        Assert.Equal("Updated category", saved.Category);
        Assert.Equal(1, saved.UserId);
    }

    [Fact]
    public async Task Update_OtherUsersTransaction_ReturnsNotFoundAndPreservesData()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.PutAsJsonAsync("/api/transactions/200", Request(999, "Hijacked"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();
        var saved = await db.Transactions.FindAsync(200);
        Assert.NotNull(saved);
        Assert.Equal(250m, saved.Amount);
        Assert.Equal("Transport", saved.Category);
        Assert.Equal(2, saved.UserId);
    }

    [Fact]
    public async Task Delete_OwnTransaction_RemovesIt()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.DeleteAsync("/api/transactions/100");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();
        Assert.Null(await db.Transactions.FindAsync(100));
    }

    [Fact]
    public async Task Delete_OtherUsersTransaction_ReturnsNotFoundAndPreservesIt()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        Authenticate(client);

        var response = await client.DeleteAsync("/api/transactions/200");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();
        var saved = await db.Transactions.FindAsync(200);
        Assert.NotNull(saved);
        Assert.Equal(2, saved.UserId);
        Assert.Equal(250m, saved.Amount);
    }

    private static object Request(decimal amount = 175.25m, string category = "Integration test") => new
    {
        amount,
        type = "Expense",
        category,
        description = "Created through the integration test",
        merchantName = "Test Merchant",
        location = "Pretoria",
        date = "2026-12-20T12:00:00Z"
    };
}

internal static class ApiIntegrationToken
{
    public static string Create(int userId, string email, string role)
    {
        const string key = "integration-test-signing-key-at-least-32-characters";
        const string issuer = "FinShield.IntegrationTests";
        var claims = new[]
        {
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString()),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Email, email),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, email),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role)
        };
        var credentials = new Microsoft.IdentityModel.Tokens.SigningCredentials(
            new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(key)),
            Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256);
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer, issuer, claims, expires: DateTime.UtcNow.AddMinutes(10), signingCredentials: credentials);
        return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
    }
}
