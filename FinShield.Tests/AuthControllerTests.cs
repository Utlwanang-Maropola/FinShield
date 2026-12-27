using FinShield.API.Controllers;
using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Xunit;

namespace FinShield.Tests;

public class AuthControllerTests
{
    private static AuthController CreateController(FakeUserRepository users)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "test-signing-key-that-is-at-least-32-characters-long",
            ["Jwt:Issuer"] = "FinShield.Tests",
            ["Jwt:Audience"] = "FinShield.Tests"
        };

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var controller = new AuthController(users, new FakeRefreshTokenRepository(), config);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        return controller;
    }

    [Fact]
    public async Task Register_CreatesUserWithLowercaseEmailAndHashedPassword()
    {
        var users = new FakeUserRepository();
        var controller = CreateController(users);

        var result = await controller.Register(
            new RegisterRequest("TEST@EXAMPLE.COM", "StrongPass123", "Test", "User"));

        var response = Assert.IsType<AuthResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        var savedUser = Assert.Single(users.Users);

        Assert.Equal("test@example.com", savedUser.Email);
        Assert.NotEqual("StrongPass123", savedUser.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify("StrongPass123", savedUser.PasswordHash));
        Assert.Equal("User", savedUser.Role);
        Assert.Equal("test@example.com", response.Email);
        Assert.False(string.IsNullOrWhiteSpace(response.Token));
    }

    [Fact]
    public async Task Register_WhenEmailAlreadyExists_ReturnsConflict()
    {
        var users = new FakeUserRepository();
        users.Users.Add(new AppUser { Email = "taken@example.com" });
        var controller = CreateController(users);

        var result = await controller.Register(
            new RegisterRequest("taken@example.com", "StrongPass123", "Test", "User"));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Single(users.Users);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokenWithExpectedClaims()
    {
        var user = new AppUser
        {
            Id = 42,
            Email = "test@example.com",
            FirstName = "Test",
            Role = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass123"),
            IsActive = true
        };
        var users = new FakeUserRepository();
        users.Users.Add(user);
        var controller = CreateController(users);

        var result = await controller.Login(new LoginRequest("test@example.com", "StrongPass123"));

        var response = Assert.IsType<AuthResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(response.Token);

        Assert.Equal("test@example.com", response.Email);
        Assert.Equal("42", token.Claims.Single(c => c.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal("User", token.Claims.Single(c => c.Type == ClaimTypes.Role).Value);
        Assert.InRange(token.ValidTo, DateTime.UtcNow.AddMinutes(59), DateTime.UtcNow.AddMinutes(61));
    }

    [Fact]
    public async Task Login_SetsRefreshCookieWithSecureAttributes()
    {
        var users = new FakeUserRepository();
        users.Users.Add(new AppUser
        {
            Id = 7,
            Email = "cookie@example.com",
            FirstName = "Cookie",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass123"),
            IsActive = true
        });
        var controller = CreateController(users);

        await controller.Login(new LoginRequest("cookie@example.com", "StrongPass123"));

        var setCookie = Assert.Single(controller.Response.Headers.SetCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_WhenUserDoesNotExist_ReturnsUnauthorized()
    {
        var controller = CreateController(new FakeUserRepository());

        var result = await controller.Login(new LoginRequest("missing@example.com", "StrongPass123"));

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Fact]
    public async Task Login_WhenPasswordIsIncorrect_ReturnsUnauthorized()
    {
        var users = new FakeUserRepository();
        users.Users.Add(new AppUser
        {
            Email = "test@example.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPass123"),
            IsActive = true
        });
        var controller = CreateController(users);

        var result = await controller.Login(new LoginRequest("test@example.com", "WrongPass123"));

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
    }

    [Fact]
    public async Task Login_WhenAccountIsSuspended_ReturnsForbid()
    {
        var users = new FakeUserRepository();
        users.Users.Add(new AppUser
        {
            Email = "suspended@example.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass123"),
            IsActive = false
        });
        var controller = CreateController(users);

        var result = await controller.Login(new LoginRequest("suspended@example.com", "StrongPass123"));

        Assert.IsType<ForbidResult>(result.Result);
    }

    private sealed class FakeRefreshTokenRepository : IRefreshTokenRepository
    {
        public List<RefreshToken> Tokens { get; } = [];

        public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash) =>
            Task.FromResult(Tokens.SingleOrDefault(t => t.TokenHash == tokenHash));

        public Task<RefreshToken> AddAsync(RefreshToken refreshToken)
        {
            refreshToken.Id = Tokens.Count + 1;
            Tokens.Add(refreshToken);
            return Task.FromResult(refreshToken);
        }

        public Task<RefreshToken> UpdateAsync(RefreshToken refreshToken) => Task.FromResult(refreshToken);

        public Task RevokeAllActiveAsync(int userId, DateTime revokedAt)
        {
            foreach (var token in Tokens.Where(t => t.UserId == userId && t.RevokedAt == null))
                token.RevokedAt = revokedAt;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUserRepository : IUserRepository
    {
        public List<AppUser> Users { get; } = [];

        public Task<bool> ExistsAsync(string email) =>
            Task.FromResult(Users.Any(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

        public Task<AppUser?> GetByEmailAsync(string email) =>
            Task.FromResult(Users.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

        public Task<AppUser?> GetByIdAsync(int id) =>
            Task.FromResult(Users.FirstOrDefault(u => u.Id == id));

        public Task<IEnumerable<AppUser>> GetAllAsync() =>
            Task.FromResult<IEnumerable<AppUser>>(Users);

        public Task<AppUser> AddAsync(AppUser user)
        {
            user.Id = Users.Count + 1;
            Users.Add(user);
            return Task.FromResult(user);
        }

        public Task<AppUser> UpdateAsync(AppUser user) => Task.FromResult(user);
    }
}
