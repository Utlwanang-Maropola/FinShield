using Xunit;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using FinShield.Infrastructure.Services;

namespace FinShield.Tests;

public class FraudDetectionServiceTests
{
    [Fact]
    public async Task AnalyzeTransactionAsync_Income_ReturnsZeroRiskWithoutQueryingHistory()
    {
        var repository = new InMemoryTransactionRepository([]);
        var service = new FraudDetectionService(repository);
        var transaction = CreateTransaction(TransactionType.Income, 5000m);

        var result = await service.AnalyzeTransactionAsync(transaction);

        Assert.False(result.IsSuspicious);
        Assert.Equal(0, result.RiskScore);
        Assert.Empty(result.TriggeredRules);
        Assert.Equal(0, repository.RangeQueryCount);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_ExpenseWithoutHistory_ReturnsNoRisk()
    {
        var repository = new InMemoryTransactionRepository([]);
        var service = new FraudDetectionService(repository);

        var result = await service.AnalyzeTransactionAsync(
            CreateTransaction(TransactionType.Expense, 250m));

        Assert.False(result.IsSuspicious);
        Assert.Equal(0, result.RiskScore);
        Assert.Empty(result.TriggeredRules);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_LargeStatisticalOutlier_FlagsTransaction()
    {
        var transactionDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var history = new[]
        {
            CreateHistoricalExpense(10m, transactionDate.AddDays(-5)),
            CreateHistoricalExpense(10m, transactionDate.AddDays(-4)),
            CreateHistoricalExpense(11m, transactionDate.AddDays(-3)),
            CreateHistoricalExpense(9m, transactionDate.AddDays(-2)),
            CreateHistoricalExpense(10m, transactionDate.AddDays(-1))
        };
        var repository = new InMemoryTransactionRepository(history);
        var service = new FraudDetectionService(repository);
        var transaction = CreateTransaction(TransactionType.Expense, 100m, transactionDate);

        var result = await service.AnalyzeTransactionAsync(transaction);

        Assert.True(result.IsSuspicious);
        Assert.Equal(45, result.RiskScore);
        Assert.Contains(result.TriggeredRules, rule => rule.StartsWith("LargeTransaction:"));
        Assert.Contains(result.TriggeredRules, rule => rule.StartsWith("ZScoreOutlier:"));
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_FiveRecentExpenses_TriggersHighVelocityRule()
    {
        var transactionDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var history = Enumerable.Range(1, 5)
            .Select(minutes => CreateHistoricalExpense(
                10m, transactionDate.AddMinutes(-minutes)))
            .ToArray();
        var repository = new InMemoryTransactionRepository(history);
        var service = new FraudDetectionService(repository);

        var result = await service.AnalyzeTransactionAsync(
            CreateTransaction(TransactionType.Expense, 10m, transactionDate));

        Assert.Equal(20, result.RiskScore);
        Assert.Contains(result.TriggeredRules, rule => rule.StartsWith("HighVelocity:"));
        Assert.False(result.IsSuspicious);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_CurrentMonthSpendIncludingNewTransaction_TriggersSpendingSpike()
    {
        var transactionDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var history = new[]
        {
            CreateHistoricalExpense(100m, new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc)),
            CreateHistoricalExpense(200m, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc))
        };
        var repository = new InMemoryTransactionRepository(history);
        var service = new FraudDetectionService(repository);

        var result = await service.AnalyzeTransactionAsync(
            CreateTransaction(TransactionType.Expense, 50m, transactionDate));

        Assert.Equal(25, result.RiskScore);
        Assert.Contains(result.TriggeredRules, rule => rule.StartsWith("SpendingSpike:"));
        Assert.False(result.IsSuspicious);
    }

    [Fact]
    public async Task AnalyzeTransactionAsync_IdenticalHistoricalAmounts_DoesNotDivideByZero()
    {
        var transactionDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var history = Enumerable.Range(1, 4)
            .Select(days => CreateHistoricalExpense(
                20m, transactionDate.AddDays(-days)))
            .ToArray();
        var repository = new InMemoryTransactionRepository(history);
        var service = new FraudDetectionService(repository);

        var result = await service.AnalyzeTransactionAsync(
            CreateTransaction(TransactionType.Expense, 20m, transactionDate));

        Assert.DoesNotContain(result.TriggeredRules, rule => rule.StartsWith("ZScoreOutlier:"));
    }


    [Fact]
    public async Task AnalyzeTransactionAsync_ZeroValueHistory_DoesNotTriggerLargeTransactionRule()
    {
        var transactionDate = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var history = new[]
        {
            CreateHistoricalExpense(0m, transactionDate.AddDays(-2)),
            CreateHistoricalExpense(0m, transactionDate.AddDays(-1))
        };
        var repository = new InMemoryTransactionRepository(history);
        var service = new FraudDetectionService(repository);

        var result = await service.AnalyzeTransactionAsync(
            CreateTransaction(TransactionType.Expense, 100m, transactionDate));

        Assert.DoesNotContain(result.TriggeredRules, rule => rule.StartsWith("LargeTransaction:"));
        Assert.DoesNotContain(result.TriggeredRules, rule => rule.StartsWith("ZScoreOutlier:"));
    }

    private static Transaction CreateTransaction(
        TransactionType type,
        decimal amount,
        DateTime? date = null) =>
        new()
        {
            Id = 999,
            UserId = 1,
            Type = type,
            Amount = amount,
            Category = "General",
            Date = date ?? new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc)
        };

    private static Transaction CreateHistoricalExpense(decimal amount, DateTime date) =>
        new()
        {
            Id = 0,
            UserId = 1,
            Type = TransactionType.Expense,
            Amount = amount,
            Category = "General",
            Date = date
        };

    private sealed class InMemoryTransactionRepository(
        IEnumerable<Transaction> transactions) : ITransactionRepository
    {
        private readonly List<Transaction> _transactions = transactions.ToList();

        public int RangeQueryCount { get; private set; }

        public Task<IEnumerable<Transaction>> GetByUserIdInRangeAsync(
            int userId, DateTime from, DateTime to)
        {
            RangeQueryCount++;
            IEnumerable<Transaction> result = _transactions.Where(t =>
                t.UserId == userId && t.Date >= from && t.Date <= to);
            return Task.FromResult(result);
        }

        public Task<IEnumerable<Transaction>> GetByUserIdAsync(
            int userId, int? month = null, int? year = null) =>
            throw new NotImplementedException();

        public Task<Transaction?> GetByIdAsync(int id, int userId) =>
            throw new NotImplementedException();

        public Task<IEnumerable<Transaction>> GetAllAsync(int? month = null, int? year = null) =>
            throw new NotImplementedException();

        public Task<Transaction> AddAsync(Transaction transaction) =>
            throw new NotImplementedException();

        public Task<Transaction> UpdateAsync(Transaction transaction) =>
            throw new NotImplementedException();

        public Task DeleteAsync(int id, int userId) =>
            throw new NotImplementedException();
    }
}
