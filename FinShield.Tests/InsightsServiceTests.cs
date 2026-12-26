using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using FinShield.Core.Services;
using Xunit;

namespace FinShield.Tests;

public class InsightsServiceTests
{
    [Fact]
    public async Task GenerateInsightsAsync_WithNoTransactionsOrBudgets_ReturnsNoInsights()
    {
        var transactions = new FakeTransactionRepository();
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = await service.GenerateInsightsAsync(1, 12, 2026);

        Assert.Empty(result);
        Assert.Contains((12, 2026), transactions.RequestedPeriods);
        Assert.Contains((11, 2026), transactions.RequestedPeriods);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenCategorySpendingIncreasesByMoreThanFiftyPercent_ReturnsWarning()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026,
            [
                Expense(1, "Groceries", 160m),
                Income(1, 1000m)
            ]),
            (11, 2026, [Expense(1, "Groceries", 100m)]));
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = (await service.GenerateInsightsAsync(1, 12, 2026)).ToList();

        var insight = Assert.Single(result.Where(i => i.Type == InsightType.SpendingIncrease));
        Assert.Equal(InsightSeverity.Warning, insight.Severity);
        Assert.Equal(60d, insight.ChangePercent);
        Assert.Equal("Groceries", insight.Category);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenCategorySpendingDecreasesByAtLeastFifteenPercent_ReturnsInfo()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026, [Expense(1, "Transport", 80m)]),
            (11, 2026, [Expense(1, "Transport", 100m)]));
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = (await service.GenerateInsightsAsync(1, 12, 2026)).ToList();

        var insight = Assert.Single(result.Where(i => i.Type == InsightType.SpendingDecrease));
        Assert.Equal(InsightSeverity.Info, insight.Severity);
        Assert.Equal(-20d, insight.ChangePercent);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenCategoryChangeIsBelowFifteenPercent_DoesNotCreateTrendInsight()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026, [Expense(1, "Food", 110m)]),
            (11, 2026, [Expense(1, "Food", 100m)]));
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = await service.GenerateInsightsAsync(1, 12, 2026);

        Assert.DoesNotContain(result, i =>
            i.Type is InsightType.SpendingIncrease or InsightType.SpendingDecrease);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenBudgetIsExceeded_ReturnsCriticalInsight()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026, [Expense(1, "Entertainment", 125m)]));
        var budgets = new FakeBudgetRepository(
            new Budget { UserId = 1, Category = "Entertainment", MonthlyLimit = 100m, Month = 12, Year = 2026 });
        var service = new InsightsService(transactions, budgets);

        var result = (await service.GenerateInsightsAsync(1, 12, 2026)).ToList();

        var insight = Assert.Single(result.Where(i => i.Type == InsightType.BudgetExceeded));
        Assert.Equal(InsightSeverity.Critical, insight.Severity);
        Assert.Equal(125d, insight.ChangePercent);
        Assert.Contains("R25", insight.Message);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenBudgetUsageReachesEightyPercent_ReturnsWarning()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026, [Expense(1, "Transport", 80m)]));
        var budgets = new FakeBudgetRepository(
            new Budget { UserId = 1, Category = "Transport", MonthlyLimit = 100m, Month = 12, Year = 2026 });
        var service = new InsightsService(transactions, budgets);

        var result = (await service.GenerateInsightsAsync(1, 12, 2026)).ToList();

        var insight = Assert.Single(result.Where(i => i.Type == InsightType.BudgetWarning));
        Assert.Equal(80d, insight.ChangePercent);
        Assert.Equal(InsightSeverity.Warning, insight.Severity);
    }

    [Theory]
    [InlineData(20, InsightSeverity.Info)]
    [InlineData(15, InsightSeverity.Warning)]
    [InlineData(5, InsightSeverity.Critical)]
    public async Task GenerateInsightsAsync_AssignsSavingsSeverityForDifferentSavingsRates(
        decimal savingsRate, InsightSeverity expectedSeverity)
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026,
            [
                Income(1, 1000m),
                Expense(1, "Living", 1000m - (1000m * savingsRate / 100m))
            ]));
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = await service.GenerateInsightsAsync(1, 12, 2026);

        var insight = Assert.Single(result, i => i.Type == InsightType.SavingsRate);
        Assert.Equal(expectedSeverity, insight.Severity);
    }

    [Fact]
    public async Task GenerateInsightsAsync_WhenThereAreExpenses_ReturnsTopSpendingCategory()
    {
        var transactions = new FakeTransactionRepository(
            (12, 2026,
            [
                Expense(1, "Food", 100m),
                Expense(1, "Transport", 250m),
                Expense(1, "Food", 50m),
                Income(1, 1000m)
            ]));
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        var result = await service.GenerateInsightsAsync(1, 12, 2026);

        var insight = Assert.Single(result, i => i.Type == InsightType.TopCategory);
        Assert.Equal("Transport", insight.Category);
        Assert.Contains("R250", insight.Message);
    }

    [Fact]
    public async Task GenerateInsightsAsync_InJanuary_RequestsDecemberOfPreviousYear()
    {
        var transactions = new FakeTransactionRepository();
        var service = new InsightsService(transactions, new FakeBudgetRepository());

        await service.GenerateInsightsAsync(1, 1, 2027);

        Assert.Contains((12, 2026), transactions.RequestedPeriods);
        Assert.Contains((1, 2027), transactions.RequestedPeriods);
    }

    private static Transaction Expense(int userId, string category, decimal amount) => new()
    {
        UserId = userId, Type = TransactionType.Expense, Category = category, Amount = amount
    };

    private static Transaction Income(int userId, decimal amount) => new()
    {
        UserId = userId, Type = TransactionType.Income, Category = "Income", Amount = amount
    };

    private sealed class FakeTransactionRepository : ITransactionRepository
    {
        private readonly Dictionary<(int Month, int Year), List<Transaction>> _transactions = [];
        public List<(int Month, int Year)> RequestedPeriods { get; } = [];

        public FakeTransactionRepository(params (int Month, int Year, List<Transaction> Transactions)[] periods)
        {
            foreach (var period in periods)
                _transactions[(period.Month, period.Year)] = period.Transactions;
        }

        public Task<IEnumerable<Transaction>> GetByUserIdAsync(int userId, int? month = null, int? year = null)
        {
            if (month.HasValue && year.HasValue)
            {
                RequestedPeriods.Add((month.Value, year.Value));
                return Task.FromResult<IEnumerable<Transaction>>(
                    _transactions.GetValueOrDefault((month.Value, year.Value), [])
                        .Where(t => t.UserId == userId).ToList());
            }

            return Task.FromResult<IEnumerable<Transaction>>([]);
        }

        public Task<Transaction?> GetByIdAsync(int id, int userId) => Task.FromResult<Transaction?>(null);
        public Task<IEnumerable<Transaction>> GetAllAsync(int? month = null, int? year = null) =>
            Task.FromResult<IEnumerable<Transaction>>([]);
        public Task<Transaction> AddAsync(Transaction transaction) => Task.FromResult(transaction);
        public Task<Transaction> UpdateAsync(Transaction transaction) => Task.FromResult(transaction);
        public Task DeleteAsync(int id, int userId) => Task.CompletedTask;
        public Task<IEnumerable<Transaction>> GetByUserIdInRangeAsync(int userId, DateTime from, DateTime to) =>
            Task.FromResult<IEnumerable<Transaction>>([]);
    }

    private sealed class FakeBudgetRepository(params Budget[] budgets) : IBudgetRepository
    {
        public Task<IEnumerable<Budget>> GetByUserIdAsync(int userId, int month, int year) =>
            Task.FromResult<IEnumerable<Budget>>(budgets.Where(b =>
                b.UserId == userId && b.Month == month && b.Year == year).ToList());

        public Task<Budget?> GetByCategoryAsync(int userId, string category, int month, int year) =>
            Task.FromResult<Budget?>(budgets.FirstOrDefault(b =>
                b.UserId == userId && b.Category == category && b.Month == month && b.Year == year));
        public Task<Budget?> GetByIdAsync(int id, int userId) => Task.FromResult<Budget?>(null);
        public Task<Budget> AddAsync(Budget budget) => Task.FromResult(budget);
        public Task<Budget> UpdateAsync(Budget budget) => Task.FromResult(budget);
        public Task DeleteAsync(int id, int userId) => Task.CompletedTask;
    }
}
