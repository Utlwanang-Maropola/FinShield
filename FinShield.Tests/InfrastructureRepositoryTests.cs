using FinShield.Core.Entities;
using FinShield.Infrastructure.Data;
using FinShield.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinShield.Tests;

internal static class RepositoryTestDatabase
{
    public static async Task<(SqliteConnection Connection, FinShieldDbContext Db)> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<FinShieldDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new FinShieldDbContext(options);
        await db.Database.EnsureCreatedAsync();

        db.Users.AddRange(
            new AppUser { Id = 1, Email = "one@example.com", FirstName = "One", LastName = "User", PasswordHash = "hash" },
            new AppUser { Id = 2, Email = "two@example.com", FirstName = "Two", LastName = "User", PasswordHash = "hash" });
        await db.SaveChangesAsync();

        return (connection, db);
    }

    public static Transaction Transaction(int userId, decimal amount = 100m, DateTime? date = null) => new()
    {
        UserId = userId,
        Amount = amount,
        Type = TransactionType.Expense,
        Category = "Food",
        Description = "Test transaction",
        Date = date ?? new DateTime(2026, 12, 10)
    };
}

public class BudgetRepositoryTests
{
    [Fact]
    public async Task GetByUserIdAsync_ReturnsOnlyMatchingUserAndPeriod()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            db.Budgets.AddRange(
                new Budget { UserId = 1, Category = "Food", MonthlyLimit = 500, Month = 12, Year = 2026 },
                new Budget { UserId = 1, Category = "Transport", MonthlyLimit = 300, Month = 11, Year = 2026 },
                new Budget { UserId = 2, Category = "Food", MonthlyLimit = 700, Month = 12, Year = 2026 });
            await db.SaveChangesAsync();

            var result = (await new BudgetRepository(db).GetByUserIdAsync(1, 12, 2026)).ToList();

            var budget = Assert.Single(result);
            Assert.Equal("Food", budget.Category);
        }
    }

    [Fact]
    public async Task GetByCategoryAndId_EnforceUserAndPeriodScope()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var budget = new Budget { UserId = 1, Category = "Food", MonthlyLimit = 500, Month = 12, Year = 2026 };
            db.Budgets.Add(budget);
            await db.SaveChangesAsync();
            var repository = new BudgetRepository(db);

            Assert.Equal(budget.Id, (await repository.GetByCategoryAsync(1, "Food", 12, 2026))!.Id);
            Assert.Null(await repository.GetByCategoryAsync(2, "Food", 12, 2026));
            Assert.Equal(budget.Id, (await repository.GetByIdAsync(budget.Id, 1))!.Id);
            Assert.Null(await repository.GetByIdAsync(budget.Id, 2));
        }
    }

    [Fact]
    public async Task AddUpdateAndDelete_PersistChanges()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var repository = new BudgetRepository(db);
            var budget = await repository.AddAsync(new Budget
            {
                UserId = 1, Category = "Food", MonthlyLimit = 500, Month = 12, Year = 2026
            });

            budget.MonthlyLimit = 650;
            await repository.UpdateAsync(budget);
            Assert.Equal(650, (await repository.GetByIdAsync(budget.Id, 1))!.MonthlyLimit);

            await repository.DeleteAsync(budget.Id, 1);
            Assert.Null(await repository.GetByIdAsync(budget.Id, 1));
        }
    }

    [Fact]
    public async Task DeleteAsync_WhenBudgetDoesNotBelongToUser_ThrowsAndPreservesBudget()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var budget = new Budget { UserId = 1, Category = "Food", MonthlyLimit = 500, Month = 12, Year = 2026 };
            db.Budgets.Add(budget);
            await db.SaveChangesAsync();

            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                new BudgetRepository(db).DeleteAsync(budget.Id, 2));

            Assert.NotNull(await db.Budgets.FindAsync(budget.Id));
        }
    }
}

public class InsightRepositoryTests
{
    [Fact]
    public async Task GetByUserIdAsync_FiltersByUserAndPeriodAndOrdersBySeverity()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            db.Insights.AddRange(
                new Insight { UserId = 1, Month = 12, Year = 2026, Title = "Info", Message = "Info", Severity = InsightSeverity.Info },
                new Insight { UserId = 1, Month = 12, Year = 2026, Title = "Critical", Message = "Critical", Severity = InsightSeverity.Critical },
                new Insight { UserId = 2, Month = 12, Year = 2026, Title = "Other", Message = "Other", Severity = InsightSeverity.Warning });
            await db.SaveChangesAsync();

            var result = (await new InsightRepository(db).GetByUserIdAsync(1, 12, 2026)).ToList();

            Assert.Equal(2, result.Count);
            Assert.Equal(InsightSeverity.Critical, result[0].Severity);
            Assert.Equal(InsightSeverity.Info, result[1].Severity);
        }
    }

    [Fact]
    public async Task AddRangeAndDeleteByUserMonth_OnlyDeleteTargetUsersPeriod()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var repository = new InsightRepository(db);
            await repository.AddRangeAsync(
            [
                new Insight { UserId = 1, Month = 12, Year = 2026, Title = "A", Message = "A" },
                new Insight { UserId = 1, Month = 11, Year = 2026, Title = "B", Message = "B" },
                new Insight { UserId = 2, Month = 12, Year = 2026, Title = "C", Message = "C" }
            ]);

            await repository.DeleteByUserMonthAsync(1, 12, 2026);

            Assert.Empty(await repository.GetByUserIdAsync(1, 12, 2026));
            Assert.Single(await repository.GetByUserIdAsync(1, 11, 2026));
            Assert.Single(await repository.GetByUserIdAsync(2, 12, 2026));
        }
    }
}

public class UserRepositoryTests
{
    [Fact]
    public async Task GetByEmailAndExistsAsync_NormalizeEmailToLowercase()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var repository = new UserRepository(db);

            Assert.Equal(1, (await repository.GetByEmailAsync("ONE@EXAMPLE.COM"))!.Id);
            Assert.True(await repository.ExistsAsync("ONE@EXAMPLE.COM"));
            Assert.False(await repository.ExistsAsync("missing@example.com"));
        }
    }

    [Fact]
    public async Task GetByIdAndGetAllAsync_ReturnExpectedUsersInNewestFirstOrder()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var older = await db.Users.FindAsync(1);
            var newer = await db.Users.FindAsync(2);
            older!.CreatedAt = new DateTime(2026, 1, 1);
            newer!.CreatedAt = new DateTime(2026, 2, 1);
            await db.SaveChangesAsync();
            var repository = new UserRepository(db);

            Assert.Equal(1, (await repository.GetByIdAsync(1))!.Id);
            var all = (await repository.GetAllAsync()).ToList();
            Assert.Equal(new[] { 2, 1 }, all.Select(u => u.Id));
        }
    }

    [Fact]
    public async Task AddAndUpdateAsync_PersistUserChanges()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var repository = new UserRepository(db);
            var user = await repository.AddAsync(new AppUser
            {
                Email = "three@example.com", FirstName = "Three", LastName = "User", PasswordHash = "hash"
            });

            user.FirstName = "Updated";
            await repository.UpdateAsync(user);

            Assert.Equal("Updated", (await repository.GetByIdAsync(user.Id))!.FirstName);
        }
    }
}

public class FraudAlertRepositoryTests
{
    [Fact]
    public async Task GetByUserAndGetAllAsync_FilterAndIncludeRelatedEntities()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var transaction1 = RepositoryTestDatabase.Transaction(1);
            var transaction2 = RepositoryTestDatabase.Transaction(2, 200m);
            db.Transactions.AddRange(transaction1, transaction2);
            await db.SaveChangesAsync();
            db.FraudAlerts.AddRange(
                new FraudAlert { UserId = 1, TransactionId = transaction1.Id, AlertType = "Large", Description = "Alert one", RiskScore = 80, Status = AlertStatus.Open, CreatedAt = new DateTime(2026, 12, 2) },
                new FraudAlert { UserId = 2, TransactionId = transaction2.Id, AlertType = "Velocity", Description = "Alert two", RiskScore = 60, Status = AlertStatus.Reviewed, CreatedAt = new DateTime(2026, 12, 1) });
            await db.SaveChangesAsync();
            var repository = new FraudAlertRepository(db);

            var userAlerts = (await repository.GetByUserIdAsync(1)).ToList();
            Assert.Single(userAlerts);
            Assert.NotNull(userAlerts[0].Transaction);

            var open = (await repository.GetAllAsync(AlertStatus.Open)).ToList();
            Assert.Single(open);
            Assert.NotNull(open[0].User);
            Assert.NotNull(open[0].Transaction);
            Assert.Equal(2, (await repository.GetAllAsync()).Count());
        }
    }

    [Fact]
    public async Task AddUpdateGetByIdAndOpenCount_WorkCorrectly()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            var transaction = RepositoryTestDatabase.Transaction(1);
            db.Transactions.Add(transaction);
            await db.SaveChangesAsync();
            var repository = new FraudAlertRepository(db);
            var alert = await repository.AddAsync(new FraudAlert
            {
                UserId = 1, TransactionId = transaction.Id, AlertType = "Large",
                Description = "Large transaction", RiskScore = 90, Status = AlertStatus.Open
            });

            Assert.Equal(1, await repository.GetOpenCountByUserIdAsync(1));
            Assert.NotNull(await repository.GetByIdAsync(alert.Id));

            alert.Status = AlertStatus.Reviewed;
            await repository.UpdateAsync(alert);

            Assert.Equal(0, await repository.GetOpenCountByUserIdAsync(1));
            Assert.Equal(AlertStatus.Reviewed, (await repository.GetByIdAsync(alert.Id))!.Status);
            Assert.Null(await repository.GetByIdAsync(-1));
        }
    }
}


public class TransactionRepositoryGetAllTests
{
    [Fact]
    public async Task GetAllAsync_FiltersByMonthAndYear_AndIncludesUser()
    {
        var (connection, db) = await RepositoryTestDatabase.CreateAsync();
        using (connection)
        using (db)
        {
            db.Transactions.AddRange(
                RepositoryTestDatabase.Transaction(1, 100m, new DateTime(2026, 12, 10)),
                RepositoryTestDatabase.Transaction(2, 200m, new DateTime(2026, 11, 10)),
                RepositoryTestDatabase.Transaction(1, 300m, new DateTime(2025, 12, 10)),
                RepositoryTestDatabase.Transaction(2, 400m, new DateTime(2026, 12, 20)));
            await db.SaveChangesAsync();

            var repository = new TransactionRepository(db);

            var all = (await repository.GetAllAsync()).ToList();
            Assert.Equal(4, all.Count);
            Assert.All(all, transaction => Assert.NotNull(transaction.User));
            Assert.Equal(new[] { 400m, 100m, 200m, 300m }, all.Select(t => t.Amount));

            var december = (await repository.GetAllAsync(month: 12)).ToList();
            Assert.Equal(3, december.Count);

            var year2026 = (await repository.GetAllAsync(year: 2026)).ToList();
            Assert.Equal(3, year2026.Count);

            var december2026 = (await repository.GetAllAsync(month: 12, year: 2026)).ToList();
            Assert.Equal(new[] { 400m, 100m }, december2026.Select(t => t.Amount));
            Assert.All(december2026, transaction => Assert.Equal(2026, transaction.Date.Year));
            Assert.All(december2026, transaction => Assert.Equal(12, transaction.Date.Month));
        }
    }
}
