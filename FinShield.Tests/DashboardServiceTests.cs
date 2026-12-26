using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using FinShield.Core.Services;
using FinShield.Infrastructure.Repositories;
using Xunit;

namespace FinShield.Tests;

public class DashboardServiceTests
{
    [Fact]
    public async Task GetSummaryAsync_CalculatesTotalsCategoriesBudgetsAndSixMonthTrends()
    {
        var transactions = new DashboardTransactionRepository();
        transactions.ByMonth[(12, 2026)] =
        [
            new Transaction { UserId = 1, Type = TransactionType.Income, Amount = 10_000, Category = "Salary", Date = new DateTime(2026, 12, 1) },
            new Transaction { UserId = 1, Type = TransactionType.Expense, Amount = 2_000, Category = "Food", Date = new DateTime(2026, 12, 2) },
            new Transaction { UserId = 1, Type = TransactionType.Expense, Amount = 1_000, Category = "Transport", Date = new DateTime(2026, 12, 3) }
        ];
        var budgets = new DashboardBudgetRepository
        {
            Budgets =
            [
                new Budget { UserId = 1, Category = "Food", MonthlyLimit = 1_500, Month = 12, Year = 2026 },
                new Budget { UserId = 1, Category = "Transport", MonthlyLimit = 2_000, Month = 12, Year = 2026 },
                new Budget { UserId = 1, Category = "Other", MonthlyLimit = 0, Month = 12, Year = 2026 }
            ]
        };
        var alerts = new DashboardFraudAlertRepository { OpenCount = 2 };

        var service = new DashboardService(transactions, budgets, alerts, new DashboardUserRepository());

        var result = await service.GetSummaryAsync(1, 12, 2026);

        Assert.Equal(10_000m, result.TotalIncome);
        Assert.Equal(3_000m, result.TotalExpenses);
        Assert.Equal(7_000m, result.NetSavings);
        Assert.Equal(70d, result.SavingsRate);
        Assert.Equal(2, result.OpenFraudAlerts);

        var categories = result.SpendingByCategory.ToList();
        Assert.Equal(new[] { "Food", "Transport" }, categories.Select(c => c.Category));
        Assert.Equal(2_000m, categories[0].Amount);
        Assert.Equal(2000d / 3000d * 100, categories[0].Percentage, 5);

        var statuses = result.BudgetStatuses.ToDictionary(b => b.Category);
        Assert.True(statuses["Food"].IsOverBudget);
        Assert.Equal(2000d / 1500d * 100, statuses["Food"].PercentUsed, 5);
        Assert.False(statuses["Transport"].IsOverBudget);
        Assert.Equal(0d, statuses["Other"].PercentUsed);

        var trends = result.MonthlyTrends.ToList();
        Assert.Equal(6, trends.Count);
        Assert.Equal("Jul 2026", trends[0].Month);
        Assert.Equal("Dec 2026", trends[^1].Month);
        Assert.Equal(10_000m, trends[^1].Income);
        Assert.Equal(3_000m, trends[^1].Expenses);
        Assert.Equal(7, transactions.RequestedPeriods.Count); // Requested month plus six trend months.
    }

    [Fact]
    public async Task GetSummaryAsync_WithNoIncomeOrTransactions_ReturnsZeroSavingsRateAndEmptyBreakdowns()
    {
        var service = new DashboardService(
            new DashboardTransactionRepository(),
            new DashboardBudgetRepository(),
            new DashboardFraudAlertRepository(),
            new DashboardUserRepository());

        var result = await service.GetSummaryAsync(1, 1, 2026);

        Assert.Equal(0m, result.TotalIncome);
        Assert.Equal(0m, result.TotalExpenses);
        Assert.Equal(0d, result.SavingsRate);
        Assert.Empty(result.SpendingByCategory);
        Assert.Empty(result.BudgetStatuses);
        Assert.Equal("Aug 2025", result.MonthlyTrends.First().Month);
        Assert.Equal("Jan 2026", result.MonthlyTrends.Last().Month);
    }

    [Fact]
    public async Task GetAdminSummaryAsync_ReturnsSystemTotalsAndTenMostRecentOpenAlerts()
    {
        var users = Enumerable.Range(1, 12)
            .Select(i => new AppUser { Id = i, Email = $"user{i}@example.com" })
            .ToList();
        var transactions = new DashboardTransactionRepository
        {
            AllTransactions =
            [
                new Transaction { UserId = 1, Amount = 100m, Type = TransactionType.Expense },
                new Transaction { UserId = 2, Amount = 250m, Type = TransactionType.Income }
            ]
        };
        var alerts = Enumerable.Range(1, 12)
            .Select(i => new FraudAlert
            {
                Id = i, UserId = 1, AlertType = $"Alert {i}", RiskScore = i * 5,
                Status = AlertStatus.Open, CreatedAt = new DateTime(2026, 12, i),
                User = users[0]
            }).ToList();

        var service = new DashboardService(
            transactions,
            new DashboardBudgetRepository(),
            new DashboardFraudAlertRepository { AllAlerts = alerts },
            new DashboardUserRepository { Users = users });

        var result = await service.GetAdminSummaryAsync();

        Assert.Equal(12, result.TotalUsers);
        Assert.Equal(2, result.TotalTransactions);
        Assert.Equal(12, result.OpenAlerts);
        Assert.Equal(350m, result.TotalTransactionVolume);
        var recent = result.RecentAlerts.ToList();
        Assert.Equal(10, recent.Count);
        Assert.Equal(12, recent[0].Id);
        Assert.Equal(3, recent[^1].Id);
        Assert.All(recent, alert => Assert.Equal("user1@example.com", alert.UserEmail));
    }
}

internal sealed class DashboardTransactionRepository : ITransactionRepository
{
    public Dictionary<(int Month, int Year), List<Transaction>> ByMonth { get; } = [];
    public List<Transaction> AllTransactions { get; init; } = [];
    public List<(int Month, int Year)> RequestedPeriods { get; } = [];

    public Task<IEnumerable<Transaction>> GetByUserIdAsync(int userId, int? month = null, int? year = null)
    {
        if (month.HasValue && year.HasValue)
        {
            RequestedPeriods.Add((month.Value, year.Value));
            return Task.FromResult<IEnumerable<Transaction>>(
                ByMonth.GetValueOrDefault((month.Value, year.Value), [])
                    .Where(t => t.UserId == userId).ToList());
        }

        return Task.FromResult<IEnumerable<Transaction>>(ByMonth.Values.SelectMany(x => x).Where(t => t.UserId == userId).ToList());
    }

    public Task<IEnumerable<Transaction>> GetAllAsync(int? month = null, int? year = null) =>
        Task.FromResult<IEnumerable<Transaction>>(AllTransactions);

    public Task<Transaction?> GetByIdAsync(int id, int userId) => Task.FromResult<Transaction?>(null);
    public Task<Transaction> AddAsync(Transaction transaction) => Task.FromResult(transaction);
    public Task<Transaction> UpdateAsync(Transaction transaction) => Task.FromResult(transaction);
    public Task DeleteAsync(int id, int userId) => Task.CompletedTask;
    public Task<IEnumerable<Transaction>> GetByUserIdInRangeAsync(int userId, DateTime from, DateTime to) =>
        Task.FromResult<IEnumerable<Transaction>>([]);
}

internal sealed class DashboardBudgetRepository : IBudgetRepository
{
    public List<Budget> Budgets { get; init; } = [];
    public Task<IEnumerable<Budget>> GetByUserIdAsync(int userId, int month, int year) =>
        Task.FromResult<IEnumerable<Budget>>(Budgets.Where(b => b.UserId == userId && b.Month == month && b.Year == year).ToList());
    public Task<Budget?> GetByCategoryAsync(int userId, string category, int month, int year) => Task.FromResult<Budget?>(null);
    public Task<Budget?> GetByIdAsync(int id, int userId) => Task.FromResult<Budget?>(null);
    public Task<Budget> AddAsync(Budget budget) => Task.FromResult(budget);
    public Task<Budget> UpdateAsync(Budget budget) => Task.FromResult(budget);
    public Task DeleteAsync(int id, int userId) => Task.CompletedTask;
}

internal sealed class DashboardFraudAlertRepository : IFraudAlertRepository
{
    public int OpenCount { get; init; }
    public List<FraudAlert> AllAlerts { get; init; } = [];
    public Task<int> GetOpenCountByUserIdAsync(int userId) => Task.FromResult(OpenCount);
    public Task<IEnumerable<FraudAlert>> GetAllAsync(AlertStatus? status = null) =>
        Task.FromResult<IEnumerable<FraudAlert>>(status.HasValue ? AllAlerts.Where(a => a.Status == status).ToList() : AllAlerts);
    public Task<IEnumerable<FraudAlert>> GetByUserIdAsync(int userId) => Task.FromResult<IEnumerable<FraudAlert>>([]);
    public Task<FraudAlert?> GetByIdAsync(int id) => Task.FromResult<FraudAlert?>(null);
    public Task<FraudAlert> AddAsync(FraudAlert alert) => Task.FromResult(alert);
    public Task<FraudAlert> UpdateAsync(FraudAlert alert) => Task.FromResult(alert);
}

internal sealed class DashboardUserRepository : IUserRepository
{
    public List<AppUser> Users { get; init; } = [];
    public Task<IEnumerable<AppUser>> GetAllAsync() => Task.FromResult<IEnumerable<AppUser>>(Users);
    public Task<AppUser?> GetByEmailAsync(string email) => Task.FromResult<AppUser?>(null);
    public Task<AppUser?> GetByIdAsync(int id) => Task.FromResult<AppUser?>(null);
    public Task<AppUser> AddAsync(AppUser user) => Task.FromResult(user);
    public Task<AppUser> UpdateAsync(AppUser user) => Task.FromResult(user);
    public Task<bool> ExistsAsync(string email) => Task.FromResult(false);
}
