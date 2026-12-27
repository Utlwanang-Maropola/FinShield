using System.Security.Claims;
using FinShield.API.Controllers;
using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace FinShield.Tests;

public class TransactionsControllerTests
{
    [Fact]
    public async Task GetAll_RequestsTransactionsForAuthenticatedUserOnly()
    {
        var repository = new FakeTransactionRepository();
        var controller = CreateController(repository);

        var response = await controller.GetAll(12, 2026);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.Equal(42, repository.LastRequestedUserId);
        Assert.Equal(12, repository.LastRequestedMonth);
        Assert.Equal(2026, repository.LastRequestedYear);
    }

    [Fact]
    public async Task GetById_WhenTransactionDoesNotBelongToUser_ReturnsNotFound()
    {
        var repository = new FakeTransactionRepository { TransactionToReturn = null };
        var controller = CreateController(repository);

        var response = await controller.GetById(99);

        Assert.IsType<NotFoundResult>(response.Result);
        Assert.Equal(42, repository.LastRequestedUserId);
    }


    [Fact]
    public async Task GetById_WhenTransactionBelongsToUser_ReturnsMappedResponse()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction
            {
                Id = 99, UserId = 42, Amount = 120m, Type = TransactionType.Expense,
                Category = "Food", Description = "Lunch", RiskScore = 15, IsFlagged = true
            }
        };
        var controller = CreateController(repository);

        var response = await controller.GetById(99);

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var body = Assert.IsType<TransactionResponse>(result.Value);
        Assert.Equal(99, body.Id);
        Assert.Equal("Expense", body.Type);
        Assert.Equal(15, body.RiskScore);
        Assert.True(body.IsFlagged);
    }

    [Fact]
    public async Task Update_WhenTransactionBelongsToUser_UpdatesAndReturnsMappedResponse()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction { Id = 99, UserId = 42, Amount = 10m }
        };
        var controller = CreateController(repository);

        var response = await controller.Update(99, CreateRequest(type: "Income"));

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var body = Assert.IsType<TransactionResponse>(result.Value);
        Assert.Equal(125.50m, repository.UpdatedTransaction!.Amount);
        Assert.Equal(TransactionType.Income, repository.UpdatedTransaction.Type);
        Assert.Equal("Food", repository.UpdatedTransaction.Category);
        Assert.Equal("Lunch", repository.UpdatedTransaction.Description);
        Assert.Equal("Cafe", repository.UpdatedTransaction.MerchantName);
        Assert.Equal("Pretoria", repository.UpdatedTransaction.Location);
        Assert.Equal(125.50m, body.Amount);
        Assert.Equal("Income", body.Type);
    }

    [Fact]
    public async Task Update_WhenEditedTransactionBecomesSuspicious_UpdatesRiskAndCreatesAlert()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction { Id = 99, UserId = 42, Amount = 10m }
        };
        var alerts = new FakeFraudAlertRepository();
        var fraudDetection = new FakeFraudDetectionService
        {
            Result = new FraudCheckResult(true, 85, ["LargeTransaction: unusually large"])
        };
        var controller = CreateController(repository, alerts, fraudDetection);

        var response = await controller.Update(99, CreateRequest());

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.Equal(1, fraudDetection.CallCount);
        Assert.True(repository.UpdatedTransaction!.IsFlagged);
        Assert.Equal(85, repository.UpdatedTransaction.RiskScore);
        Assert.Equal(99, alerts.AddedAlert!.TransactionId);
        Assert.Equal(42, alerts.AddedAlert.UserId);
        Assert.Equal(85, alerts.AddedAlert.RiskScore);
        Assert.Equal(AlertStatus.Open, alerts.AddedAlert.Status);
    }

    [Fact]
    public async Task Update_WhenTransactionIsNoLongerSuspicious_ClosesExistingOpenAlert()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction { Id = 99, UserId = 42, Amount = 500m, RiskScore = 85, IsFlagged = true }
        };
        var existingAlert = new FraudAlert
        {
            Id = 7, UserId = 42, TransactionId = 99, RiskScore = 85,
            Status = AlertStatus.Open, AlertType = "LargeTransaction"
        };
        var alerts = new FakeFraudAlertRepository { ExistingAlerts = [existingAlert] };
        var controller = CreateController(repository, alerts);

        var response = await controller.Update(99, CreateRequest(type: "Income"));

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.False(repository.UpdatedTransaction!.IsFlagged);
        Assert.Equal(0, repository.UpdatedTransaction.RiskScore);
        Assert.Equal(AlertStatus.Dismissed, alerts.UpdatedAlert!.Status);
        Assert.Equal("System (transaction updated)", alerts.UpdatedAlert.ResolvedBy);
        Assert.NotNull(alerts.UpdatedAlert.ResolvedAt);
    }

    [Fact]
    public async Task Update_WhenEditedTransactionBecomesSuspiciousAgain_ReopensExistingAlert()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction { Id = 99, UserId = 42, Amount = 10m }
        };
        var existingAlert = new FraudAlert
        {
            Id = 7, UserId = 42, TransactionId = 99, RiskScore = 20,
            Status = AlertStatus.Reviewed, ResolvedBy = "admin@example.com", ResolvedAt = DateTime.UtcNow
        };
        var alerts = new FakeFraudAlertRepository { ExistingAlerts = [existingAlert] };
        var fraudDetection = new FakeFraudDetectionService
        {
            Result = new FraudCheckResult(true, 90, ["LargeTransaction: unusually large"])
        };
        var controller = CreateController(repository, alerts, fraudDetection);

        var response = await controller.Update(99, CreateRequest());

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.Equal(AlertStatus.Open, alerts.UpdatedAlert!.Status);
        Assert.Null(alerts.UpdatedAlert.ResolvedAt);
        Assert.Null(alerts.UpdatedAlert.ResolvedBy);
        Assert.Equal(90, alerts.UpdatedAlert.RiskScore);
        Assert.Equal("LargeTransaction", alerts.UpdatedAlert.AlertType);
    }

    [Fact]
    public async Task Update_WithInvalidTransactionType_ReturnsBadRequestWithoutUpdating()
    {
        var repository = new FakeTransactionRepository
        {
            TransactionToReturn = new Transaction { Id = 99, UserId = 42 }
        };
        var controller = CreateController(repository);

        var response = await controller.Update(99, CreateRequest(type: "Transfer"));

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Fact]
    public async Task Update_WhenTransactionDoesNotBelongToUser_ReturnsNotFound()
    {
        var repository = new FakeTransactionRepository { TransactionToReturn = null };
        var controller = CreateController(repository);

        var response = await controller.Update(99, CreateRequest());

        Assert.IsType<NotFoundResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Fact]
    public async Task Create_WithInvalidTransactionType_ReturnsBadRequestWithoutSaving()
    {
        var repository = new FakeTransactionRepository();
        var fraudDetection = new FakeFraudDetectionService();
        var controller = CreateController(repository, fraudDetection: fraudDetection);

        var response = await controller.Create(CreateRequest(type: "Transfer"));

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.False(repository.AddCalled);
        Assert.Equal(0, fraudDetection.CallCount);
    }

    [Fact]
    public async Task Create_AssignsAuthenticatedUserAndRunsFraudDetection()
    {
        var repository = new FakeTransactionRepository();
        var fraudDetection = new FakeFraudDetectionService();
        var controller = CreateController(repository, fraudDetection: fraudDetection);

        var response = await controller.Create(CreateRequest());

        var created = Assert.IsType<CreatedAtActionResult>(response.Result);
        var body = Assert.IsType<TransactionResponse>(created.Value);
        Assert.Equal(42, repository.AddedTransaction!.UserId);
        Assert.Equal("Expense", body.Type);
        Assert.Equal(1, fraudDetection.CallCount);
    }

    [Fact]
    public async Task Create_WhenFraudDetectionFlagsTransaction_UpdatesTransactionAndCreatesAlert()
    {
        var repository = new FakeTransactionRepository();
        var alerts = new FakeFraudAlertRepository();
        var fraudDetection = new FakeFraudDetectionService
        {
            Result = new FraudCheckResult(true, 85, ["LargeTransaction: unusually large"])
        };
        var controller = CreateController(repository, alerts, fraudDetection);

        await controller.Create(CreateRequest());

        Assert.True(repository.UpdateCalled);
        Assert.True(repository.UpdatedTransaction!.IsFlagged);
        Assert.Equal(85, repository.UpdatedTransaction.RiskScore);
        Assert.NotNull(alerts.AddedAlert);
        Assert.Equal(42, alerts.AddedAlert!.UserId);
        Assert.Equal(repository.UpdatedTransaction.Id, alerts.AddedAlert.TransactionId);
        Assert.Equal("LargeTransaction", alerts.AddedAlert.AlertType);
        Assert.Equal(85, alerts.AddedAlert.RiskScore);
    }

    [Fact]
    public async Task Delete_WhenRepositoryReportsMissingTransaction_ReturnsNotFound()
    {
        var repository = new FakeTransactionRepository { ThrowOnDelete = true };
        var controller = CreateController(repository);

        var response = await controller.Delete(99);

        Assert.IsType<NotFoundResult>(response);
        Assert.Equal(42, repository.LastRequestedUserId);
    }


    [Fact]
    public async Task ImportCsv_WhenFileIsNullOrEmpty_ReturnsBadRequest()
    {
        var controller = CreateController();

        var nullResponse = await controller.ImportCsv(null!);
        var emptyResponse = await controller.ImportCsv(CreateCsvFile(string.Empty));

        Assert.IsType<BadRequestObjectResult>(nullResponse.Result);
        Assert.IsType<BadRequestObjectResult>(emptyResponse.Result);
    }

    [Fact]
    public async Task ImportCsv_ImportsValidRowsAndReportsInvalidRows()
    {
        var repository = new FakeTransactionRepository();
        var fraudDetection = new FakeFraudDetectionService();
        var controller = CreateController(repository, fraudDetection: fraudDetection);
        var csv = """
            Date,Amount,Type,Category,Description,MerchantName
            2026-12-01,250.50,Expense,Food,Lunch,Cafe
            invalid-date,100,Expense,Food,Invalid date
            2026-12-03,-10,Expense,Food,Invalid amount
            2026-12-04,50,Transfer,Other,Invalid type
            too,few,columns
            """;

        var response = await controller.ImportCsv(CreateCsvFile(csv));

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var body = Assert.IsType<CsvImportResult>(result.Value);
        Assert.Equal(1, body.Imported);
        Assert.Equal(4, body.Skipped);
        Assert.Equal(4, body.Errors.Count());
        Assert.Equal(1, repository.AddCallCount);
        Assert.Equal(1, fraudDetection.CallCount);
        Assert.Equal(42, repository.AddedTransaction!.UserId);
        Assert.Equal(250.50m, repository.AddedTransaction.Amount);
        Assert.Equal("Food", repository.AddedTransaction.Category);
        Assert.Equal("Lunch", repository.AddedTransaction.Description);
        Assert.Equal("Cafe", repository.AddedTransaction.MerchantName);
    }

    [Fact]
    public async Task ImportCsv_ParsesQuotedCommasInDescriptionAndMerchant()
    {
        var repository = new FakeTransactionRepository();
        var controller = CreateController(repository);
        var csv = """
            Date,Amount,Type,Category,Description,MerchantName
            2026-12-07,75,Expense,Food,"Lunch, with a colleague","Cafe, Pretoria"
            """;

        var response = await controller.ImportCsv(CreateCsvFile(csv));

        var body = Assert.IsType<CsvImportResult>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(1, body.Imported);
        Assert.Equal("Lunch, with a colleague", repository.AddedTransaction!.Description);
        Assert.Equal("Cafe, Pretoria", repository.AddedTransaction.MerchantName);
    }

    [Fact]
    public async Task ImportCsv_WhenFileExceedsFiveMegabytes_ReturnsBadRequest()
    {
        var controller = CreateController();
        var content = new string('a', 5 * 1024 * 1024 + 1);

        var response = await controller.ImportCsv(CreateCsvFile(content));

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }

    [Fact]
    public async Task ImportCsv_WhenOptionalColumnsAreMissing_UsesEmptyDescriptionAndNullMerchant()
    {
        var repository = new FakeTransactionRepository();
        var controller = CreateController(repository);
        var csv = """
            Date,Amount,Type,Category
            2026-12-05,75,Income,Salary
            """;

        var response = await controller.ImportCsv(CreateCsvFile(csv));

        var body = Assert.IsType<CsvImportResult>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(1, body.Imported);
        Assert.Equal(string.Empty, repository.AddedTransaction!.Description);
        Assert.Null(repository.AddedTransaction.MerchantName);
    }

    [Fact]
    public async Task ImportCsv_WhenFraudDetectionFlagsTransaction_UpdatesItAndCreatesAlert()
    {
        var repository = new FakeTransactionRepository();
        var alerts = new FakeFraudAlertRepository();
        var fraudDetection = new FakeFraudDetectionService
        {
            Result = new FraudCheckResult(true, 92, ["Velocity: multiple transactions"])
        };
        var controller = CreateController(repository, alerts, fraudDetection);
        var csv = """
            Date,Amount,Type,Category
            2026-12-06,500,Expense,Shopping
            """;

        var response = await controller.ImportCsv(CreateCsvFile(csv));

        var body = Assert.IsType<CsvImportResult>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(1, body.Imported);
        Assert.True(repository.UpdateCalled);
        Assert.True(repository.UpdatedTransaction!.IsFlagged);
        Assert.Equal(92, repository.UpdatedTransaction.RiskScore);
        Assert.Equal("Velocity", alerts.AddedAlert!.AlertType);
        Assert.Equal(42, alerts.AddedAlert.UserId);
        Assert.Equal(repository.UpdatedTransaction.Id, alerts.AddedAlert.TransactionId);
    }

    private static IFormFile CreateCsvFile(string content)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, stream.Length, "file", "transactions.csv");
    }

    private static TransactionsController CreateController(
        FakeTransactionRepository? repository = null,
        FakeFraudAlertRepository? alerts = null,
        FakeFraudDetectionService? fraudDetection = null)
    {
        var controller = new TransactionsController(
            repository ?? new FakeTransactionRepository(),
            alerts ?? new FakeFraudAlertRepository(),
            fraudDetection ?? new FakeFraudDetectionService());

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "42"), new Claim(ClaimTypes.Email, "user@example.com")],
            "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        return controller;
    }

    private static TransactionRequest CreateRequest(string type = "Expense") =>
        new(125.50m, type, "Food", "Lunch", "Cafe", "Pretoria",
            new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));

    private sealed class FakeTransactionRepository : ITransactionRepository
    {
        public Transaction? TransactionToReturn { get; set; } = new() { Id = 99, UserId = 42 };
        public Transaction? AddedTransaction { get; private set; }
        public Transaction? UpdatedTransaction { get; private set; }
        public bool AddCalled { get; private set; }
        public int AddCallCount { get; private set; }
        public bool UpdateCalled { get; private set; }
        public bool ThrowOnDelete { get; set; }
        public int LastRequestedUserId { get; private set; }
        public int? LastRequestedMonth { get; private set; }
        public int? LastRequestedYear { get; private set; }

        public Task<IEnumerable<Transaction>> GetByUserIdAsync(int userId, int? month = null, int? year = null)
        {
            LastRequestedUserId = userId;
            LastRequestedMonth = month;
            LastRequestedYear = year;
            return Task.FromResult<IEnumerable<Transaction>>([]);
        }

        public Task<Transaction?> GetByIdAsync(int id, int userId)
        {
            LastRequestedUserId = userId;
            return Task.FromResult(TransactionToReturn);
        }

        public Task<IEnumerable<Transaction>> GetAllAsync(int? month = null, int? year = null) =>
            Task.FromResult<IEnumerable<Transaction>>([]);

        public Task<Transaction> AddAsync(Transaction transaction)
        {
            AddCalled = true;
            AddCallCount++;
            transaction.Id = 123;
            AddedTransaction = transaction;
            return Task.FromResult(transaction);
        }

        public Task<Transaction> UpdateAsync(Transaction transaction)
        {
            UpdateCalled = true;
            UpdatedTransaction = transaction;
            return Task.FromResult(transaction);
        }

        public Task DeleteAsync(int id, int userId)
        {
            LastRequestedUserId = userId;
            if (ThrowOnDelete) throw new KeyNotFoundException();
            return Task.CompletedTask;
        }

        public Task<IEnumerable<Transaction>> GetByUserIdInRangeAsync(int userId, DateTime from, DateTime to) =>
            Task.FromResult<IEnumerable<Transaction>>([]);
    }

    private sealed class FakeFraudAlertRepository : IFraudAlertRepository
    {
        public FraudAlert? AddedAlert { get; private set; }
        public FraudAlert? UpdatedAlert { get; private set; }
        public List<FraudAlert> ExistingAlerts { get; set; } = [];

        public Task<IEnumerable<FraudAlert>> GetByUserIdAsync(int userId) =>
            Task.FromResult<IEnumerable<FraudAlert>>(ExistingAlerts.Where(alert => alert.UserId == userId).ToList());

        public Task<IEnumerable<FraudAlert>> GetAllAsync(AlertStatus? status = null) =>
            Task.FromResult<IEnumerable<FraudAlert>>([]);

        public Task<FraudAlert?> GetByIdAsync(int id) => Task.FromResult<FraudAlert?>(null);

        public Task<FraudAlert> AddAsync(FraudAlert alert)
        {
            AddedAlert = alert;
            ExistingAlerts.Add(alert);
            return Task.FromResult(alert);
        }

        public Task<FraudAlert> UpdateAsync(FraudAlert alert)
        {
            UpdatedAlert = alert;
            return Task.FromResult(alert);
        }

        public Task<int> GetOpenCountByUserIdAsync(int userId) => Task.FromResult(0);
    }

    private sealed class FakeFraudDetectionService : IFraudDetectionService
    {
        public FraudCheckResult Result { get; set; } = new(false, 0, []);
        public int CallCount { get; private set; }

        public Task<FraudCheckResult> AnalyzeTransactionAsync(Transaction transaction)
        {
            CallCount++;
            return Task.FromResult(Result);
        }
    }
}
