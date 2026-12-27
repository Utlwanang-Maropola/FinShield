using System.Security.Claims;
using FinShield.API.Controllers;
using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace FinShield.Tests;

public class AdminControllerCoverageTests
{
    [Fact]
    public async Task GetSummary_ReturnsDashboardSummary()
    {
        var dashboard = new AdminDashboardFake();
        var controller = CreateController(new AdminUserRepositoryFake(), new AdminAlertRepositoryFake(), dashboard);

        var response = await controller.GetSummary();

        Assert.IsType<OkObjectResult>(response);
        Assert.Equal(1, dashboard.CallCount);
    }

    [Fact]
    public async Task GetUsers_MapsUserDetails()
    {
        var users = new AdminUserRepositoryFake
        {
            Users =
            [
                new AppUser { Id = 4, Email = "admin@example.com", FirstName = "Admin", LastName = "User", Role = "Admin", IsActive = false, CreatedAt = new DateTime(2026, 1, 2) }
            ]
        };
        var controller = CreateController(users, new AdminAlertRepositoryFake(), new AdminDashboardFake());

        var response = await controller.GetUsers();

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var user = Assert.IsType<UserAdminResponse>(Assert.Single(Assert.IsAssignableFrom<IEnumerable<UserAdminResponse>>(result.Value)));
        Assert.Equal(4, user.Id);
        Assert.Equal("admin@example.com", user.Email);
        Assert.False(user.IsActive);
    }

    [Fact]
    public async Task ToggleUser_WhenUserDoesNotExist_ReturnsNotFound()
    {
        var users = new AdminUserRepositoryFake();
        var controller = CreateController(users, new AdminAlertRepositoryFake(), new AdminDashboardFake());

        var response = await controller.ToggleUser(9, new ToggleUserRequest(false));

        Assert.IsType<NotFoundResult>(response);
        Assert.False(users.UpdateCalled);
    }

    [Fact]
    public async Task ToggleUser_UpdatesAccountStatus()
    {
        var user = new AppUser { Id = 9, IsActive = true };
        var users = new AdminUserRepositoryFake { UserToReturn = user };
        var controller = CreateController(users, new AdminAlertRepositoryFake(), new AdminDashboardFake());

        var response = await controller.ToggleUser(9, new ToggleUserRequest(false));

        Assert.IsType<NoContentResult>(response);
        Assert.False(user.IsActive);
        Assert.True(users.UpdateCalled);
    }

    [Fact]
    public async Task GetAllAlerts_ParsesValidStatusAndMapsRelatedDetails()
    {
        var alerts = new AdminAlertRepositoryFake
        {
            Alerts =
            [
                new FraudAlert
                {
                    Id = 3, AlertType = "Velocity", Description = "Repeated activity", RiskScore = 75,
                    Status = AlertStatus.Open, CreatedAt = new DateTime(2026, 12, 1),
                    User = new AppUser { Email = "user@example.com", FirstName = "Test" },
                    Transaction = new Transaction { Amount = 500, Category = "Shopping", Date = new DateTime(2026, 12, 1) }
                }
            ]
        };
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        var response = await controller.GetAllAlerts("Open");

        Assert.Equal(AlertStatus.Open, alerts.RequestedStatus);
        var result = Assert.IsType<OkObjectResult>(response.Result);
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<object>>(result.Value));
    }

    [Fact]
    public async Task GetAllAlerts_WithUnknownStatusDoesNotApplyStatusFilter()
    {
        var alerts = new AdminAlertRepositoryFake();
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        await controller.GetAllAlerts("not-a-status");

        Assert.Null(alerts.RequestedStatus);
    }

    [Fact]
    public async Task GetAllAlerts_WithoutStatusDoesNotApplyStatusFilter()
    {
        var alerts = new AdminAlertRepositoryFake();
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        await controller.GetAllAlerts(null);

        Assert.Null(alerts.RequestedStatus);
    }

    [Fact]
    public async Task ResolveAlert_WhenAlertDoesNotExist_ReturnsNotFound()
    {
        var alerts = new AdminAlertRepositoryFake();
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        var response = await controller.ResolveAlert(99, new ResolveAlertRequest("Reviewed"));

        Assert.IsType<NotFoundResult>(response);
        Assert.False(alerts.UpdateCalled);
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    public async Task ResolveAlert_WithNonResolutionStatus_ReturnsBadRequest(string action)
    {
        var alerts = new AdminAlertRepositoryFake { AlertToReturn = new FraudAlert { Id = 2 } };
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        var response = await controller.ResolveAlert(2, new ResolveAlertRequest(action));

        Assert.IsType<BadRequestObjectResult>(response);
        Assert.False(alerts.UpdateCalled);
    }

    [Fact]
    public async Task ResolveAlert_WithInvalidAction_ReturnsBadRequest()
    {
        var alerts = new AdminAlertRepositoryFake { AlertToReturn = new FraudAlert { Id = 2 } };
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        var response = await controller.ResolveAlert(2, new ResolveAlertRequest("Invalid"));

        Assert.IsType<BadRequestObjectResult>(response);
        Assert.False(alerts.UpdateCalled);
    }

    [Theory]
    [InlineData("Reviewed", AlertStatus.Reviewed)]
    [InlineData("Dismissed", AlertStatus.Dismissed)]
    public async Task ResolveAlert_WithValidAction_UpdatesStatusAndResolutionDetails(string action, AlertStatus expected)
    {
        var alert = new FraudAlert { Id = 2, Status = AlertStatus.Open };
        var alerts = new AdminAlertRepositoryFake { AlertToReturn = alert };
        var controller = CreateController(new AdminUserRepositoryFake(), alerts, new AdminDashboardFake());

        var response = await controller.ResolveAlert(2, new ResolveAlertRequest(action));

        Assert.IsType<NoContentResult>(response);
        Assert.Equal(expected, alert.Status);
        Assert.Equal("admin@example.com", alert.ResolvedBy);
        Assert.NotNull(alert.ResolvedAt);
        Assert.True(alerts.UpdateCalled);
    }

    private static AdminController CreateController(
        AdminUserRepositoryFake users, AdminAlertRepositoryFake alerts, AdminDashboardFake dashboard)
    {
        var controller = new AdminController(users, alerts, dashboard);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.Email, "admin@example.com"), new Claim(ClaimTypes.Role, "Admin")], "Test"))
            }
        };
        return controller;
    }

    private sealed class AdminUserRepositoryFake : IUserRepository
    {
        public List<AppUser> Users { get; init; } = [];
        public AppUser? UserToReturn { get; init; }
        public bool UpdateCalled { get; private set; }
        public Task<IEnumerable<AppUser>> GetAllAsync() => Task.FromResult<IEnumerable<AppUser>>(Users);
        public Task<AppUser?> GetByIdAsync(int id) => Task.FromResult(UserToReturn?.Id == id ? UserToReturn : null);
        public Task<AppUser?> GetByEmailAsync(string email) => Task.FromResult<AppUser?>(null);
        public Task<AppUser> AddAsync(AppUser user) => Task.FromResult(user);
        public Task<AppUser> UpdateAsync(AppUser user) { UpdateCalled = true; return Task.FromResult(user); }
        public Task<bool> ExistsAsync(string email) => Task.FromResult(false);
    }

    private sealed class AdminAlertRepositoryFake : IFraudAlertRepository
    {
        public List<FraudAlert> Alerts { get; init; } = [];
        public FraudAlert? AlertToReturn { get; init; }
        public AlertStatus? RequestedStatus { get; private set; }
        public bool UpdateCalled { get; private set; }
        public Task<IEnumerable<FraudAlert>> GetAllAsync(AlertStatus? status = null)
        {
            RequestedStatus = status;
            return Task.FromResult<IEnumerable<FraudAlert>>(Alerts);
        }
        public Task<FraudAlert?> GetByIdAsync(int id) => Task.FromResult(AlertToReturn?.Id == id ? AlertToReturn : null);
        public Task<IEnumerable<FraudAlert>> GetByUserIdAsync(int userId) => Task.FromResult<IEnumerable<FraudAlert>>([]);
        public Task<FraudAlert> AddAsync(FraudAlert alert) => Task.FromResult(alert);
        public Task<FraudAlert> UpdateAsync(FraudAlert alert) { UpdateCalled = true; return Task.FromResult(alert); }
        public Task<int> GetOpenCountByUserIdAsync(int userId) => Task.FromResult(0);
    }

    private sealed class AdminDashboardFake : IDashboardService
    {
        public int CallCount { get; private set; }
        public Task<DashboardSummary> GetSummaryAsync(int userId, int month, int year) =>
            Task.FromResult(new DashboardSummary(0, 0, 0, 0, 0, [], [], []));
        public Task<AdminSummary> GetAdminSummaryAsync()
        {
            CallCount++;
            return Task.FromResult(new AdminSummary(1, 2, 3, 400m, []));
        }
    }
}
