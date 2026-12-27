using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace FinShield.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private const string RefreshCookieName = "fs_refresh";
        private const int DefaultRefreshTokenDays = 7;
        private readonly IUserRepository _users;
        private readonly IRefreshTokenRepository _refreshTokens;
        private readonly IConfiguration _config;

        public AuthController(
            IUserRepository users,
            IRefreshTokenRepository refreshTokens,
            IConfiguration config)
        {
            _users = users;
            _refreshTokens = refreshTokens;
            _config = config;
        }

        [HttpPost("register")]
        [EnableRateLimiting("auth-register")]
        public async Task<ActionResult<AuthResponse>> Register(RegisterRequest req)
        {
            if (await _users.ExistsAsync(req.Email))
                return Conflict("Email already registered.");

            var user = new AppUser
            {
                Email = req.Email.ToLowerInvariant(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password),
                FirstName = req.FirstName,
                LastName = req.LastName,
                Role = "User"
            };

            await _users.AddAsync(user);
            return Ok(await CreateAuthResponseAsync(user));
        }

        [HttpPost("login")]
        [EnableRateLimiting("auth-login")]
        public async Task<ActionResult<AuthResponse>> Login(LoginRequest req)
        {
            var user = await _users.GetByEmailAsync(req.Email);

            if (user is null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
                return Unauthorized("Invalid credentials.");

            if (!user.IsActive)
                return Forbid();

            return Ok(await CreateAuthResponseAsync(user));
        }

        [HttpPost("refresh")]
        [EnableRateLimiting("auth-refresh")]
        public async Task<ActionResult<AuthResponse>> Refresh()
        {
            if (!HasTrustedOrigin())
                return StatusCode(StatusCodes.Status403Forbidden);

            if (!Request.Cookies.TryGetValue(RefreshCookieName, out var rawToken) ||
                string.IsNullOrWhiteSpace(rawToken))
            {
                ClearRefreshCookie();
                return Unauthorized();
            }

            var now = DateTime.UtcNow;
            var tokenHash = HashRefreshToken(rawToken);
            var storedToken = await _refreshTokens.GetByTokenHashAsync(tokenHash);

            if (storedToken is null)
            {
                ClearRefreshCookie();
                return Unauthorized();
            }

            // A previously rotated token being presented again indicates reuse.
            // Revoke every active session for the affected account.
            if (storedToken.RevokedAt.HasValue)
            {
                await _refreshTokens.RevokeAllActiveAsync(storedToken.UserId, now);
                ClearRefreshCookie();
                return Unauthorized();
            }

            if (storedToken.ExpiresAt <= now || !storedToken.User.IsActive)
            {
                storedToken.RevokedAt = now;
                await _refreshTokens.UpdateAsync(storedToken);
                ClearRefreshCookie();
                return Unauthorized();
            }

            var nextRawToken = GenerateRefreshToken();
            var nextHash = HashRefreshToken(nextRawToken);

            storedToken.RevokedAt = now;
            storedToken.ReplacedByTokenHash = nextHash;
            await _refreshTokens.UpdateAsync(storedToken);

            await _refreshTokens.AddAsync(new RefreshToken
            {
                UserId = storedToken.UserId,
                TokenHash = nextHash,
                CreatedAt = now,
                ExpiresAt = now.AddDays(GetRefreshTokenLifetimeDays())
            });

            SetRefreshCookie(nextRawToken, now.AddDays(GetRefreshTokenLifetimeDays()));
            return Ok(CreateAuthResponse(storedToken.User));
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            if (!HasTrustedOrigin())
                return StatusCode(StatusCodes.Status403Forbidden);

            if (Request.Cookies.TryGetValue(RefreshCookieName, out var rawToken) &&
                !string.IsNullOrWhiteSpace(rawToken))
            {
                var storedToken = await _refreshTokens.GetByTokenHashAsync(HashRefreshToken(rawToken));
                if (storedToken is not null && !storedToken.RevokedAt.HasValue)
                {
                    storedToken.RevokedAt = DateTime.UtcNow;
                    await _refreshTokens.UpdateAsync(storedToken);
                }
            }

            ClearRefreshCookie();
            return NoContent();
        }

        private async Task<AuthResponse> CreateAuthResponseAsync(AppUser user)
        {
            var now = DateTime.UtcNow;
            var rawToken = GenerateRefreshToken();
            await _refreshTokens.AddAsync(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = HashRefreshToken(rawToken),
                CreatedAt = now,
                ExpiresAt = now.AddDays(GetRefreshTokenLifetimeDays())
            });
            SetRefreshCookie(rawToken, now.AddDays(GetRefreshTokenLifetimeDays()));
            return CreateAuthResponse(user);
        }

        private AuthResponse CreateAuthResponse(AppUser user) =>
            new(GenerateAccessToken(user), user.Email, user.FirstName, user.Role);

        private int GetAccessTokenLifetimeMinutes()
        {
            const int defaultLifetimeMinutes = 60;
            var configuredValue = _config["Jwt:AccessTokenMinutes"];

            if (string.IsNullOrWhiteSpace(configuredValue))
                return defaultLifetimeMinutes;

            if (!int.TryParse(configuredValue, out var minutes) || minutes < 5 || minutes > 1440)
                throw new InvalidOperationException("Jwt:AccessTokenMinutes must be between 5 and 1440 minutes.");

            return minutes;
        }

        private int GetRefreshTokenLifetimeDays()
        {
            var configuredValue = _config["Jwt:RefreshTokenDays"];
            if (string.IsNullOrWhiteSpace(configuredValue))
                return DefaultRefreshTokenDays;

            if (!int.TryParse(configuredValue, out var days) || days < 1 || days > 90)
                throw new InvalidOperationException("Jwt:RefreshTokenDays must be between 1 and 90 days.");

            return days;
        }

        private string GenerateAccessToken(AppUser user)
        {
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Name, user.FirstName),
                new Claim(ClaimTypes.Role, user.Role)
            };

            var token = new JwtSecurityToken(
                issuer: _config["Jwt:Issuer"],
                audience: _config["Jwt:Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(GetAccessTokenLifetimeMinutes()),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        // Refresh and logout authenticate through an automatically attached cookie.
        // Require an exact configured Origin so a hostile site cannot trigger either action.
        private bool HasTrustedOrigin()
        {
            var origin = Request.Headers.Origin.ToString();
            if (string.IsNullOrWhiteSpace(origin) ||
                !Uri.TryCreate(origin, UriKind.Absolute, out var requestOrigin) ||
                requestOrigin.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(requestOrigin.Query) ||
                !string.IsNullOrEmpty(requestOrigin.Fragment) ||
                !string.IsNullOrEmpty(requestOrigin.UserInfo))
            {
                return false;
            }

            var trustedOrigins = _config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            return trustedOrigins.Any(configured =>
                Uri.TryCreate(configured, UriKind.Absolute, out var trustedOrigin) &&
                string.Equals(
                    requestOrigin.GetLeftPart(UriPartial.Authority),
                    trustedOrigin.GetLeftPart(UriPartial.Authority),
                    StringComparison.OrdinalIgnoreCase));
        }

        private static string GenerateRefreshToken() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

        private static string HashRefreshToken(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        private void SetRefreshCookie(string token, DateTime expires)
        {
            Response.Cookies.Append(RefreshCookieName, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = !_config.GetValue<bool>("Cookies:AllowInsecureLocalDevelopment"),
                SameSite = SameSiteMode.Lax,
                Path = "/api/auth",
                Expires = new DateTimeOffset(expires),
                IsEssential = true
            });
        }

        private void ClearRefreshCookie()
        {
            Response.Cookies.Delete(RefreshCookieName, new CookieOptions
            {
                HttpOnly = true,
                Secure = !_config.GetValue<bool>("Cookies:AllowInsecureLocalDevelopment"),
                SameSite = SameSiteMode.Lax,
                Path = "/api/auth"
            });
        }
    }
}