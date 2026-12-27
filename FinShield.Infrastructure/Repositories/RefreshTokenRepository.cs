using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using FinShield.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FinShield.Infrastructure.Repositories
{
    public class RefreshTokenRepository : IRefreshTokenRepository
    {
        private readonly FinShieldDbContext _db;

        public RefreshTokenRepository(FinShieldDbContext db) => _db = db;

        public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash) =>
            _db.RefreshTokens.Include(t => t.User)
                .SingleOrDefaultAsync(t => t.TokenHash == tokenHash);

        public async Task<RefreshToken> AddAsync(RefreshToken refreshToken)
        {
            _db.RefreshTokens.Add(refreshToken);
            await _db.SaveChangesAsync();
            return refreshToken;
        }

        public async Task<RefreshToken> UpdateAsync(RefreshToken refreshToken)
        {
            _db.RefreshTokens.Update(refreshToken);
            await _db.SaveChangesAsync();
            return refreshToken;
        }

        public async Task RevokeAllActiveAsync(int userId, DateTime revokedAt)
        {
            var activeTokens = await _db.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > revokedAt)
                .ToListAsync();

            foreach (var token in activeTokens)
                token.RevokedAt = revokedAt;

            await _db.SaveChangesAsync();
        }
    }
}