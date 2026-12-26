using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FinShield.API.Controllers;
using FinShield.API.DTOs;
using FinShield.API.Middleware;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinShield.Tests;

public class DashboardControllerCoverageTests
{
    [Fact]
    public async Task GetSummary_UsesAuthenticatedUserAndRequestedPeriod()
    {
        var service = new ControllerDashboardService();
        var controller = new DashboardController(service);
        SetUser(controller);

        var response = await controller.GetSummary(4, 2025);

        Assert.IsType<OkObjectResult>(response);
        Assert.Equal(42, service.UserId);
        Assert.Equal(4, service.Month);
        Assert.Equal(2025, service.Year);
    }

    [Fact]
    public async Task GetSummary_DefaultsMissingPeriodToCurrentUtcMonthAndYear()
    {
        var service = new ControllerDashboardService();
        var controller = new DashboardController(service);
        SetUser(controller);
        var now = DateTime.UtcNow;

        await controller.GetSummary(null, null);

        Assert.Equal(now.Month, service.Month);
        Assert.Equal(now.Year, service.Year);
    }

    private static void SetUser(ControllerBase controller) =>
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "42")], "Test"))
            }
        };

    private sealed class ControllerDashboardService : IDashboardService
    {
        public int UserId { get; private set; }
        public int Month { get; private set; }
        public int Year { get; private set; }
        public Task<DashboardSummary> GetSummaryAsync(int userId, int month, int year)
        {
            UserId = userId; Month = month; Year = year;
            return Task.FromResult(new DashboardSummary(0, 0, 0, 0, 0, [], [], []));
        }
        public Task<AdminSummary> GetAdminSummaryAsync() =>
            Task.FromResult(new AdminSummary(0, 0, 0, 0, []));
    }
}

public class InsightsControllerCoverageTests
{
    [Fact]
    public async Task Get_UsesAuthenticatedUserAndRequestedPeriod()
    {
        var repository = new ControllerInsightRepository
        {
            Insights =
            [
                new Insight { Id = 8, Type = InsightType.SpendingIncrease, Title = "Increase", Message = "Spending rose", Category = "Food", ChangePercent = 25, Severity = InsightSeverity.Warning, GeneratedAt = new DateTime(2026, 3, 2) }
            ]
        };
        var controller = CreateController(new ControllerInsightsService(), repository);

        var response = await controller.Get(3, 2026);

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var mapped = Assert.Single(Assert.IsAssignableFrom<IEnumerable<InsightResponse>>(result.Value));
        Assert.Equal(8, mapped.Id);
        Assert.Equal("SpendingIncrease", mapped.Type);
        Assert.Equal("Increase", mapped.Title);
        Assert.Equal("Food", mapped.Category);
        Assert.Equal(25d, mapped.ChangePercent);
        Assert.Equal("Warning", mapped.Severity);
        Assert.Equal(42, repository.UserId);
        Assert.Equal(3, repository.Month);
        Assert.Equal(2026, repository.Year);
    }

    [Fact]
    public async Task Get_DefaultsMissingPeriodToCurrentUtcMonthAndYear()
    {
        var repository = new ControllerInsightRepository();
        var controller = CreateController(new ControllerInsightsService(), repository);
        var now = DateTime.UtcNow;

        await controller.Get(null, null);

        Assert.Equal(now.Month, repository.Month);
        Assert.Equal(now.Year, repository.Year);
    }

    [Fact]
    public async Task Generate_DeletesOldInsightsGeneratesAssignsUserAndPersistsNewInsights()
    {
        var repository = new ControllerInsightRepository();
        var service = new ControllerInsightsService
        {
            Generated =
            [
                new Insight { Id = 7, UserId = 999, Type = InsightType.TopCategory, Title = "Top", Message = "Food", Severity = InsightSeverity.Info }
            ]
        };
        var controller = CreateController(service, repository);

        var response = await controller.Generate(12, 2026);

        var result = Assert.IsType<OkObjectResult>(response.Result);
        var mapped = Assert.Single(Assert.IsAssignableFrom<IEnumerable<InsightResponse>>(result.Value));
        Assert.Equal("TopCategory", mapped.Type);
        Assert.Equal("Info", mapped.Severity);
        Assert.Equal((42, 12, 2026), repository.DeletedPeriod);
        Assert.Equal((42, 12, 2026), service.RequestedPeriod);
        var saved = Assert.Single(repository.Saved);
        Assert.Equal(42, saved.UserId);
        Assert.Equal(7, saved.Id);
    }

    [Fact]
    public async Task Generate_DefaultsMissingPeriodToCurrentUtcMonthAndYear()
    {
        var repository = new ControllerInsightRepository();
        var service = new ControllerInsightsService();
        var controller = CreateController(service, repository);
        var now = DateTime.UtcNow;

        await controller.Generate(null, null);

        Assert.Equal((42, now.Month, now.Year), repository.DeletedPeriod);
        Assert.Equal((42, now.Month, now.Year), service.RequestedPeriod);
    }

    private static InsightsController CreateController(ControllerInsightsService service, ControllerInsightRepository repository)
    {
        var controller = new InsightsController(service, repository);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "42")], "Test"))
            }
        };
        return controller;
    }

    private sealed class ControllerInsightsService : IInsightsService
    {
        public List<Insight> Generated { get; init; } = [];
        public (int UserId, int Month, int Year) RequestedPeriod { get; private set; }
        public Task<IEnumerable<Insight>> GenerateInsightsAsync(int userId, int month, int year)
        {
            RequestedPeriod = (userId, month, year);
            return Task.FromResult<IEnumerable<Insight>>(Generated);
        }
    }

    private sealed class ControllerInsightRepository : IInsightRepository
    {
        public int UserId { get; private set; }
        public int Month { get; private set; }
        public int Year { get; private set; }
        public (int UserId, int Month, int Year) DeletedPeriod { get; private set; }
        public List<Insight> Saved { get; private set; } = [];
        public List<Insight> Insights { get; init; } = [];
        public Task<IEnumerable<Insight>> GetByUserIdAsync(int userId, int month, int year)
        {
            UserId = userId; Month = month; Year = year;
            return Task.FromResult<IEnumerable<Insight>>(Insights);
        }
        public Task DeleteByUserMonthAsync(int userId, int month, int year)
        {
            DeletedPeriod = (userId, month, year);
            return Task.CompletedTask;
        }
        public Task AddRangeAsync(IEnumerable<Insight> insights)
        {
            Saved = insights.ToList();
            return Task.CompletedTask;
        }
    }
}

public class ExceptionHandlingMiddlewareCoverageTests
{
    [Fact]
    public async Task InvokeAsync_WhenNextCompletes_PassesThroughResponse()
    {
        var middleware = new ExceptionHandlingMiddleware(
            context => { context.Response.StatusCode = 202; return Task.CompletedTask; },
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(202, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(typeof(KeyNotFoundException), 404, "record missing")]
    [InlineData(typeof(UnauthorizedAccessException), 403, "access denied")]
    [InlineData(typeof(InvalidOperationException), 500, "An unexpected error occurred.")]
    public async Task InvokeAsync_ConvertsExceptionsToSafeJsonResponses(
        Type exceptionType, int expectedStatus, string expectedMessage)
    {
        Exception exception = exceptionType == typeof(KeyNotFoundException)
            ? new KeyNotFoundException("record missing")
            : exceptionType == typeof(UnauthorizedAccessException)
                ? new UnauthorizedAccessException("access denied")
                : new InvalidOperationException("sensitive internal detail");
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw exception,
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Equal("application/json", context.Response.ContentType);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(expectedMessage, document.RootElement.GetProperty("error").GetString());
        Assert.DoesNotContain("sensitive internal detail", await ReadBody(context.Response.Body));
    }

    private static async Task<string> ReadBody(Stream stream)
    {
        stream.Position = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }
}
