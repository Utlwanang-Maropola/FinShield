using FinShield.Core.Entities;
using FinShield.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinShield.Tests;

public sealed class FinShieldApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        _connection.Open();

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\MSSQLLocalDB;Database=FinShieldTests;Trusted_Connection=True;",
                ["Jwt:Key"] = "integration-test-signing-key-at-least-32-characters",
                ["Jwt:Issuer"] = "FinShield.IntegrationTests",
                ["Jwt:Audience"] = "FinShield.IntegrationTests"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<FinShieldDbContext>();
            services.RemoveAll<DbContextOptions<FinShieldDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FinShieldDbContext>>();

            services.AddSingleton(_connection);
            services.AddDbContext<FinShieldDbContext>(options =>
                options.UseSqlite(_connection));
        });
    }

    public void ResetAndSeedDatabase()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinShieldDbContext>();

        db.Database.EnsureDeleted();
        db.Database.EnsureCreated();

        var user = new AppUser
        {
            Id = 1,
            Email = "user@example.com",
            PasswordHash = "not-used-in-these-tests",
            FirstName = "Regular",
            LastName = "User",
            Role = "User",
            IsActive = true
        };

        var secondUser = new AppUser
        {
            Id = 2,
            Email = "other@example.com",
            PasswordHash = "not-used-in-these-tests",
            FirstName = "Other",
            LastName = "User",
            Role = "User",
            IsActive = true
        };

        var admin = new AppUser
        {
            Id = 3,
            Email = "admin@example.com",
            PasswordHash = "not-used-in-these-tests",
            FirstName = "System",
            LastName = "Admin",
            Role = "Admin",
            IsActive = true
        };

        db.Users.AddRange(user, secondUser, admin);
        db.Transactions.AddRange(
            new Transaction
            {
                Id = 100,
                UserId = 1,
                Amount = 125.50m,
                Type = TransactionType.Expense,
                Category = "Groceries",
                Description = "User one transaction",
                Date = new DateTime(2026, 12, 1)
            },
            new Transaction
            {
                Id = 200,
                UserId = 2,
                Amount = 250m,
                Type = TransactionType.Expense,
                Category = "Transport",
                Description = "User two transaction",
                Date = new DateTime(2026, 12, 2)
            });

        db.SaveChanges();

        db.FraudAlerts.AddRange(
            new FraudAlert
            {
                Id = 1000, UserId = 1, TransactionId = 100,
                AlertType = "LargeTransaction", Description = "User one alert",
                RiskScore = 85, Status = AlertStatus.Open
            },
            new FraudAlert
            {
                Id = 2000, UserId = 2, TransactionId = 200,
                AlertType = "Velocity", Description = "User two private alert",
                RiskScore = 70, Status = AlertStatus.Open
            });
        db.SaveChanges();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _connection.Dispose();
    }
}
