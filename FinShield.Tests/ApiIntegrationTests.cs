using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace FinShield.Tests;

public class ApiIntegrationTests
{
    private const string JwtKey = "integration-test-signing-key-at-least-32-characters";
    private const string JwtIssuer = "FinShield.IntegrationTests";
    private const string JwtAudience = "FinShield.IntegrationTests";

    [Fact]
    public async Task Transactions_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/transactions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_RegularUserToken_ReturnsForbidden()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/admin/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_AdminToken_AllowsAccess()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(3, "admin@example.com", "Admin"));

        var response = await client.GetAsync("/api/admin/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetTransaction_OtherUsersTransaction_ReturnsNotFound()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/transactions/200");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetTransaction_OwnTransaction_ReturnsOk()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/transactions/100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetTransactions_ReturnsOnlyAuthenticatedUsersRecords()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/transactions");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("User one transaction", body);
        Assert.DoesNotContain("User two transaction", body);
    }


    [Fact]
    public async Task FraudAlerts_ReturnsOnlyAuthenticatedUsersAlerts()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/fraud");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("User one alert", body);
        Assert.DoesNotContain("User two private alert", body);
        Assert.DoesNotContain("other@example.com", body);
    }

    [Fact]
    public async Task ResolveFraudAlert_OwnAlert_UpdatesStatus()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await PatchJsonAsync(client, "/api/fraud/1000/resolve",
            new { action = "Reviewed" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var alert = await db.FraudAlerts.FindAsync(1000);
        Assert.NotNull(alert);
        Assert.Equal(FinShield.Core.Entities.AlertStatus.Reviewed, alert.Status);
        Assert.Equal("user@example.com", alert.ResolvedBy);
        Assert.NotNull(alert.ResolvedAt);
    }

    [Fact]
    public async Task ResolveFraudAlert_OtherUsersAlert_ReturnsNotFoundAndPreservesIt()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.PatchAsJsonAsync("/api/fraud/2000/resolve",
            new { action = "Reviewed" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var alert = await db.FraudAlerts.FindAsync(2000);
        Assert.NotNull(alert);
        Assert.Equal(FinShield.Core.Entities.AlertStatus.Open, alert.Status);
        Assert.Null(alert.ResolvedAt);
    }

    [Fact]
    public async Task ResolveFraudAlert_InvalidAction_ReturnsBadRequestWithoutChangingAlert()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.PatchAsJsonAsync("/api/fraud/1000/resolve",
            new { action = "Delete" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var alert = await db.FraudAlerts.FindAsync(1000);
        Assert.NotNull(alert);
        Assert.Equal(FinShield.Core.Entities.AlertStatus.Open, alert.Status);
    }

    [Fact]
    public async Task ProtectedEndpoints_RejectInvalidSignatureAndExpiredTokens()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User", "wrong-signing-key-that-is-also-over-32-chars"));
        var invalidSignature = await client.GetAsync("/api/transactions");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidSignature.StatusCode);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User", expires: DateTime.UtcNow.AddMinutes(-5)));
        var expired = await client.GetAsync("/api/transactions");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }


    private static Task<HttpResponseMessage> PatchJsonAsync(HttpClient client, string uri, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, uri)
        {
            Content = JsonContent.Create(body)
        };
        return client.SendAsync(request);
    }

    private static string CreateToken(int userId, string email, string role, string? signingKey = null, DateTime? expires = null)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Name, email),
            new Claim(ClaimTypes.Role, role)
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? JwtKey)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: JwtIssuer,
            audience: JwtAudience,
            claims: claims,
            expires: expires ?? DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
