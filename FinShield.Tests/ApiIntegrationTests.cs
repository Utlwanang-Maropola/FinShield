using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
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

    private static string CreateToken(int userId, string email, string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Name, email),
            new Claim(ClaimTypes.Role, role)
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: JwtIssuer,
            audience: JwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
