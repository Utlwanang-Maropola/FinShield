using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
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




    [Fact]
    public async Task Login_ExceedingRateLimit_ReturnsTooManyRequests()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/login",
                new { email = "missing@example.com", password = "WrongPassword123" });
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        var limited = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "missing@example.com", password = "WrongPassword123" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }


    [Fact]
    public async Task Login_Refresh_RotatesRefreshCookieAndReturnsNewAccessToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("fs_refresh=", StringComparison.Ordinal));
        var firstCookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal)));
        var firstToken = firstCookie.Split(';')[0];

        client.DefaultRequestHeaders.Add("Cookie", firstToken);
        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { });
        client.DefaultRequestHeaders.Remove("Cookie");

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var secondCookie = Assert.Single(refresh.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal)));
        Assert.NotEqual(firstToken, secondCookie.Split(';')[0]);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.Equal(2, await verifyDb.RefreshTokens.CountAsync());
        Assert.NotNull(await verifyDb.RefreshTokens.SingleAsync(token => token.RevokedAt != null));
    }

    [Fact]
    public async Task Refresh_ReusedRotatedToken_RevokesAllActiveSessions()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];

        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var firstRefresh = await client.PostAsJsonAsync("/api/auth/refresh", new { });
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);

        // Replay the original refresh token after it has been rotated.
        var replay = await client.PostAsJsonAsync("/api/auth/refresh", new { });
        client.DefaultRequestHeaders.Remove("Cookie");
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        using var verifyScope = factory.Services.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.All(await dbVerify.RefreshTokens.Where(token => token.UserId == 1).ToListAsync(),
            token => Assert.NotNull(token.RevokedAt));
    }

    [Fact]
    public async Task Refresh_UntrustedOrigin_ReturnsForbiddenWithoutRevokingToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var verifyScope = factory.Services.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.Single(await dbVerify.RefreshTokens.Where(token => token.UserId == 1 && token.RevokedAt == null).ToListAsync());
    }

    [Fact]
    public async Task Logout_TrustedOrigin_RevokesRefreshTokenAndClearsCookie()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("fs_refresh=;", StringComparison.Ordinal));
        using var verifyScope = factory.Services.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var storedToken = await dbVerify.RefreshTokens.SingleAsync();
        Assert.NotNull(storedToken.RevokedAt);
    }

    [Fact]
    public async Task Logout_UntrustedOrigin_ReturnsForbiddenAndDoesNotRevokeToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { });

        Assert.Equal(HttpStatusCode.Forbidden, logout.StatusCode);
        using var verifyScope = factory.Services.CreateScope();
        var dbVerify = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.Null((await dbVerify.RefreshTokens.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_ReturnsUnauthorizedAndRevokesToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var storedToken = await db.RefreshTokens.SingleAsync();
            storedToken.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.NotNull((await verifyDb.RefreshTokens.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task Refresh_SuspendedAccount_ReturnsUnauthorizedAndRevokesToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Origin", "http://localhost:4200");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")
            .Where(value => value.StartsWith("fs_refresh=", StringComparison.Ordinal))).Split(';')[0];

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var response = await client.PostAsJsonAsync("/api/auth/refresh", new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        Assert.NotNull((await verifyDb.RefreshTokens.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task SuspendedUser_CannotLogIn()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.IsActive = false;
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPassword123");
            await db.SaveChangesAsync();
        }

        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "user@example.com", password = "CorrectPassword123" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SuspendedUser_CannotUsePreviouslyIssuedToken()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            var user = await db.Users.FindAsync(1);
            Assert.NotNull(user);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/transactions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admin_CanResolveAnotherUsersFraudAlert()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(3, "admin@example.com", "Admin"));

        var response = await PatchJsonAsync(client, "/api/admin/alerts/2000/resolve",
            new { action = "Dismissed" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var alert = await db.FraudAlerts.FindAsync(2000);
        Assert.NotNull(alert);
        Assert.Equal(FinShield.Core.Entities.AlertStatus.Dismissed, alert.Status);
        Assert.Equal("admin@example.com", alert.ResolvedBy);
    }

    [Fact]
    public async Task CreateTransaction_IgnoresUserIdSuppliedInRequest()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.PostAsJsonAsync("/api/transactions", new
        {
            userId = 2,
            amount = 45.50m,
            type = "Expense",
            category = "Food",
            description = "Ownership boundary test",
            date = new DateTime(2026, 12, 10)
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
        var created = await db.Transactions.SingleAsync(t => t.Description == "Ownership boundary test");
        Assert.Equal(1, created.UserId);
    }

    [Fact]
    public async Task Insights_ReturnsOnlyAuthenticatedUsersInsights()
    {
        using var factory = new FinShieldApiFactory();
        using var client = factory.CreateClient();
        factory.ResetAndSeedDatabase();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinShield.Infrastructure.Data.FinShieldDbContext>();
            db.Insights.AddRange(
                new FinShield.Core.Entities.Insight
                {
                    Id = 3001, UserId = 1, Type = FinShield.Core.Entities.InsightType.TopCategory,
                    Title = "User one insight", Message = "Private insight one", Month = 12, Year = 2026
                },
                new FinShield.Core.Entities.Insight
                {
                    Id = 3002, UserId = 2, Type = FinShield.Core.Entities.InsightType.TopCategory,
                    Title = "User two insight", Message = "Private insight two", Month = 12, Year = 2026
                });
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateToken(1, "user@example.com", "User"));

        var response = await client.GetAsync("/api/insights?month=12&year=2026");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("User one insight", body);
        Assert.DoesNotContain("User two insight", body);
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
