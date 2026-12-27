using System.Security.Claims;
using FinShield.API.Controllers;
using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace FinShield.Tests;

public class FraudControllerTests
{
    [Fact]
    public async Task GetMyAlerts_RequestsAlertsForAuthenticatedUser()
    {
        var repository = new FakeFraudAlertRepository();
        var controller = CreateController(repository);

        var response = await controller.GetMyAlerts();

        var result = Assert.IsType<OkObjectResult>(response.Result);
        Assert.Equal(42, repository.LastRequestedUserId);
        var alerts = Assert.IsAssignableFrom<IEnumerable<FraudAlertResponse>>(result.Value);
        Assert.Single(alerts);
        Assert.Equal("LargeTransaction", alerts.First().AlertType);
        Assert.Equal(125.50m, alerts.First().Transaction.Amount);
    }

    [Fact]
    public async Task Resolve_WhenAlertDoesNotExist_ReturnsNotFound()
    {
        var repository = new FakeFraudAlertRepository { AlertToReturn = null };
        var controller = CreateController(repository);

        var response = await controller.Resolve(99, new ResolveAlertRequest("Reviewed"));

        Assert.IsType<NotFoundResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Fact]
    public async Task Resolve_WhenAlertBelongsToAnotherUser_ReturnsNotFound()
    {
        var repository = new FakeFraudAlertRepository
        {
            AlertToReturn = CreateAlert(userId: 77)
        };
        var controller = CreateController(repository);

        var response = await controller.Resolve(99, new ResolveAlertRequest("Reviewed"));

        Assert.IsType<NotFoundResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public async Task Resolve_WithNonResolutionStatus_ReturnsBadRequest(string action)
    {
        var repository = new FakeFraudAlertRepository();
        var controller = CreateController(repository);

        var response = await controller.Resolve(99, new ResolveAlertRequest(action));

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Fact]
    public async Task Resolve_WithInvalidAction_ReturnsBadRequest()
    {
        var repository = new FakeFraudAlertRepository();
        var controller = CreateController(repository);

        var response = await controller.Resolve(99, new ResolveAlertRequest("Closed"));

        Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.False(repository.UpdateCalled);
    }

    [Theory]
    [InlineData("Reviewed", AlertStatus.Reviewed)]
    [InlineData("Dismissed", AlertStatus.Dismissed)]
    public async Task Resolve_WithValidAction_UpdatesStatusAndResolutionDetails(
        string action, AlertStatus expectedStatus)
    {
        var repository = new FakeFraudAlertRepository();
        var controller = CreateController(repository);

        var response = await controller.Resolve(99, new ResolveAlertRequest(action));

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var body = Assert.IsType<FraudAlertResponse>(result.Value);
        Assert.Equal(expectedStatus.ToString(), body.Status);
        Assert.Equal(expectedStatus, repository.UpdatedAlert!.Status);
        Assert.Equal("user@example.com", repository.UpdatedAlert.ResolvedBy);
        Assert.NotNull(repository.UpdatedAlert.ResolvedAt);
        Assert.True(repository.UpdateCalled);
    }

    private static FraudController CreateController(FakeFraudAlertRepository repository)
    {
        var controller = new FraudController(repository);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "42"),
             new Claim(ClaimTypes.Email, "user@example.com")],
            "Test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static FraudAlert CreateAlert(int userId = 42) => new()
    {
        Id = 99,
        UserId = userId,
        TransactionId = 123,
        AlertType = "LargeTransaction",
        Description = "Transaction exceeds normal spending pattern.",
        RiskScore = 85,
        Status = AlertStatus.Open,
        CreatedAt = DateTime.UtcNow,
        Transaction = new Transaction
        {
            Id = 123,
            UserId = userId,
            Amount = 125.50m,
            Type = TransactionType.Expense,
            Category = "Food",
            Description = "Lunch",
            MerchantName = "Cafe",
            Location = "Pretoria",
            Date = DateTime.UtcNow,
            RiskScore = 85,
            IsFlagged = true
        }
    };

    private sealed class FakeFraudAlertRepository : IFraudAlertRepository
    {
        public FraudAlert? AlertToReturn { get; set; } = CreateAlert();
        public FraudAlert? UpdatedAlert { get; private set; }
        public bool UpdateCalled { get; private set; }
        public int LastRequestedUserId { get; private set; }

        public Task<IEnumerable<FraudAlert>> GetByUserIdAsync(int userId)
        {
            LastRequestedUserId = userId;
            return Task.FromResult<IEnumerable<FraudAlert>>(
                AlertToReturn is null ? [] : [AlertToReturn]);
        }

        public Task<IEnumerable<FraudAlert>> GetAllAsync(AlertStatus? status = null) =>
            Task.FromResult<IEnumerable<FraudAlert>>([]);

        public Task<FraudAlert?> GetByIdAsync(int id) =>
            Task.FromResult(AlertToReturn);

        public Task<FraudAlert> AddAsync(FraudAlert alert) =>
            Task.FromResult(alert);

        public Task<FraudAlert> UpdateAsync(FraudAlert alert)
        {
            UpdateCalled = true;
            UpdatedAlert = alert;
            return Task.FromResult(alert);
        }

        public Task<int> GetOpenCountByUserIdAsync(int userId) =>
            Task.FromResult(0);
    }
}
