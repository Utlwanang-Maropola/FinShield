using System.ComponentModel.DataAnnotations;
using FinShield.API.DTOs;
using FinShield.API.Controllers;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Xunit;

namespace FinShield.Tests;

public class DtoContractTests
{
    [Fact]
    public void BudgetRequest_ExposesValuesAndValidatesValidInput()
    {
        var request = new BudgetRequest("Groceries", 2500m, 12, 2026);
        var validationResults = ValidateConstructorParameters(request);
        var valid = validationResults.Count == 0;

        Assert.True(valid);
        Assert.Empty(validationResults);
        Assert.Equal("Groceries", request.Category);
        Assert.Equal(2500m, request.MonthlyLimit);
        Assert.Equal(12, request.Month);
        Assert.Equal(2026, request.Year);
    }

    [Theory]
    [InlineData("", 100, 1, 2026)]
    [InlineData("Food", 0, 1, 2026)]
    [InlineData("Food", 100, 13, 2026)]
    [InlineData("Food", 100, 1, 2019)]
    public void BudgetRequest_RejectsInvalidValues(string category, decimal limit, int month, int year)
    {
        var request = new BudgetRequest(category, limit, month, year);
        var validationResults = ValidateConstructorParameters(request);

        var valid = validationResults.Count == 0;

        Assert.False(valid);
        Assert.NotEmpty(validationResults);
    }


    private static List<ValidationResult> ValidateConstructorParameters(BudgetRequest request)
    {
        var results = new List<ValidationResult>();
        var constructor = typeof(BudgetRequest).GetConstructors().Single();
        foreach (var parameter in constructor.GetParameters())
        {
            var property = typeof(BudgetRequest).GetProperty(parameter.Name!,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)!;
            var value = property.GetValue(request);
            var attributes = parameter.GetCustomAttributes(typeof(ValidationAttribute), inherit: true)
                .Cast<ValidationAttribute>();
            Validator.TryValidateValue(value,
                new ValidationContext(request) { MemberName = parameter.Name },
                results, attributes);
        }
        return results;
    }

    [Fact]
    public void BudgetResponse_ExposesAllReturnedFields()
    {
        var response = new BudgetResponse(5, "Transport", 1800m, 6, 2026);

        Assert.Equal(5, response.Id);
        Assert.Equal("Transport", response.Category);
        Assert.Equal(1800m, response.MonthlyLimit);
        Assert.Equal(6, response.Month);
        Assert.Equal(2026, response.Year);
    }

    [Fact]
    public void FraudAlertResponse_ExposesAlertAndNestedTransactionFields()
    {
        var transaction = new TransactionResponse(
            7, 450m, "Expense", "Shopping", "Electronics", "Store", "Pretoria",
            new DateTime(2026, 12, 20), 85, true);
        var response = new FraudAlertResponse(
            3, 7, "LargeTransaction", "Unusual purchase", 85, "Open",
            new DateTime(2026, 12, 20), transaction);

        Assert.Equal(3, response.Id);
        Assert.Equal(7, response.TransactionId);
        Assert.Equal("LargeTransaction", response.AlertType);
        Assert.Equal("Unusual purchase", response.Description);
        Assert.Equal(85, response.RiskScore);
        Assert.Equal("Open", response.Status);
        Assert.Equal(new DateTime(2026, 12, 20), response.CreatedAt);
        Assert.Equal("Expense", response.Transaction.Type);
        Assert.Equal("Shopping", response.Transaction.Category);
        Assert.Equal("Electronics", response.Transaction.Description);
        Assert.Equal("Store", response.Transaction.MerchantName);
        Assert.Equal("Pretoria", response.Transaction.Location);
        Assert.Equal(450m, response.Transaction.Amount);
        Assert.Equal(85, response.Transaction.RiskScore);
        Assert.True(response.Transaction.IsFlagged);
    }
}
