using FinShield.API.DTOs;
using FinShield.Core.Entities;
using FinShield.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using System.Security.Claims;

namespace FinShield.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize] // All endpoints require a valid JWT token
    public class TransactionsController : ControllerBase
    {
        private readonly ITransactionRepository _repo;
        private readonly IFraudAlertRepository _fraudAlerts;
        private readonly IFraudDetectionService _fraudDetection;

        // Helper property to get the logged in user's ID from the JWT token
        // ClaimTypes.NameIdentifier maps to the user ID we set when generating the token
        private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        public TransactionsController(
            ITransactionRepository repo,
            IFraudAlertRepository fraudAlerts,
            IFraudDetectionService fraudDetection)
        {
            _repo = repo;
            _fraudAlerts = fraudAlerts;
            _fraudDetection = fraudDetection;
        }

        /// <summary>
        /// Returns all transactions for the logged in user.
        /// Optionally filtered by month and year for the dashboard.
        /// </summary>
        [HttpGet]
        public async Task<ActionResult<IEnumerable<TransactionResponse>>> GetAll(
            [FromQuery] int? month, [FromQuery] int? year)
        {
            var transactions = await _repo.GetByUserIdAsync(UserId, month, year);
            return Ok(transactions.Select(Map));
        }

        /// <summary>
        /// Returns a single transaction by ID.
        /// Only returns it if it belongs to the logged in user - prevents users
        /// from accessing each other's transactions.
        /// </summary>
        [HttpGet("{id}")]
        public async Task<ActionResult<TransactionResponse>> GetById(int id)
        {
            var transaction = await _repo.GetByIdAsync(id, UserId);
            return transaction is null ? NotFound() : Ok(Map(transaction));
        }

        /// <summary>
        /// Creates a new transaction and immediately runs fraud detection on it.
        /// If the fraud engine flags it, a FraudAlert is automatically created.
        /// </summary>
        [HttpPost]
        public async Task<ActionResult<TransactionResponse>> Create(TransactionRequest req)
        {
            if (!Enum.TryParse<TransactionType>(req.Type, out var type))
                return BadRequest("Invalid type. Use 'Income' or 'Expense'.");

            var transaction = await _repo.AddAsync(new Transaction
            {
                UserId = UserId,
                Amount = req.Amount,
                Type = type,
                Category = req.Category,
                Description = req.Description ?? string.Empty,
                MerchantName = req.MerchantName,
                Location = req.Location,
                Date = req.Date
            });

            // Run fraud detection on every new expense transaction
            // This happens automatically - the user does not need to trigger it
            var result = await _fraudDetection.AnalyzeTransactionAsync(transaction);
            if (result.IsSuspicious)
            {
                // Update the transaction with its risk score and flag it
                transaction.RiskScore = result.RiskScore;
                transaction.IsFlagged = true;
                await _repo.UpdateAsync(transaction);

                // Create a fraud alert so it appears in the alerts dashboard
                await _fraudAlerts.AddAsync(new FraudAlert
                {
                    UserId = UserId,
                    TransactionId = transaction.Id,
                    // Join all triggered rule names into one string
                    AlertType = string.Join(", ", result.TriggeredRules.Select(r => r.Split(':')[0])),
                    // Full descriptions of all triggered rules
                    Description = string.Join(" | ", result.TriggeredRules),
                    RiskScore = result.RiskScore
                });
            }

            return CreatedAtAction(nameof(GetById), new { id = transaction.Id }, Map(transaction));
        }

        /// <summary>
        /// Updates an existing transaction.
        /// Only the owner of the transaction can update it.
        /// </summary>
        [HttpPut("{id}")]
        public async Task<ActionResult<TransactionResponse>> Update(int id, TransactionRequest req)
        {
            var transaction = await _repo.GetByIdAsync(id, UserId);
            if (transaction is null) return NotFound();

            if (!Enum.TryParse<TransactionType>(req.Type, out var type))
                return BadRequest("Invalid type.");

            transaction.Amount = req.Amount;
            transaction.Type = type;
            transaction.Category = req.Category;
            transaction.Description = req.Description ?? string.Empty;
            transaction.MerchantName = req.MerchantName;
            transaction.Location = req.Location;
            transaction.Date = req.Date;

            // Re-run fraud detection because an edit can materially change the risk profile.
            var fraudResult = await _fraudDetection.AnalyzeTransactionAsync(transaction);
            transaction.RiskScore = fraudResult.IsSuspicious ? fraudResult.RiskScore : 0;
            transaction.IsFlagged = fraudResult.IsSuspicious;

            var updatedTransaction = await _repo.UpdateAsync(transaction);
            var existingAlert = (await _fraudAlerts.GetByUserIdAsync(UserId))
                .FirstOrDefault(alert => alert.TransactionId == transaction.Id);

            if (fraudResult.IsSuspicious)
            {
                if (existingAlert is null)
                {
                    await _fraudAlerts.AddAsync(new FraudAlert
                    {
                        UserId = UserId,
                        TransactionId = transaction.Id,
                        AlertType = string.Join(", ", fraudResult.TriggeredRules.Select(rule => rule.Split(':')[0])),
                        Description = string.Join(" | ", fraudResult.TriggeredRules),
                        RiskScore = fraudResult.RiskScore
                    });
                }
                else
                {
                    // A newly suspicious edit is a new risk state, so reopen a previously resolved alert.
                    existingAlert.AlertType = string.Join(", ", fraudResult.TriggeredRules.Select(rule => rule.Split(':')[0]));
                    existingAlert.Description = string.Join(" | ", fraudResult.TriggeredRules);
                    existingAlert.RiskScore = fraudResult.RiskScore;
                    existingAlert.Status = AlertStatus.Open;
                    existingAlert.ResolvedAt = null;
                    existingAlert.ResolvedBy = null;
                    await _fraudAlerts.UpdateAsync(existingAlert);
                }
            }
            else if (existingAlert is { Status: AlertStatus.Open })
            {
                // Close stale alerts when an edit means the transaction is no longer suspicious.
                existingAlert.Status = AlertStatus.Dismissed;
                existingAlert.ResolvedAt = DateTime.UtcNow;
                existingAlert.ResolvedBy = "System (transaction updated)";
                existingAlert.Description = "Transaction updated; it no longer meets the fraud detection threshold.";
                await _fraudAlerts.UpdateAsync(existingAlert);
            }

            return Ok(Map(updatedTransaction));
        }

        /// <summary>
        /// Deletes a transaction.
        /// Only the owner can delete their own transactions.
        /// </summary>
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _repo.DeleteAsync(id, UserId);
                return NoContent();
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
        }

        /// <summary>
        /// Bulk imports transactions from a CSV file.
        /// Expected CSV format: Date (yyyy-MM-dd), Amount, Type, Category, Description, MerchantName
        /// Fraud detection runs on each imported transaction automatically.
        /// </summary>
        [HttpPost("import/csv")]
        [RequestSizeLimit(5 * 1024 * 1024)]
        public async Task<ActionResult<CsvImportResult>> ImportCsv(IFormFile file)
        {
            const long maxFileSize = 5 * 1024 * 1024;

            if (file is null || file.Length == 0)
                return BadRequest("No file uploaded.");

            if (file.Length > maxFileSize)
                return BadRequest("The CSV file must be 5 MB or smaller.");

            var imported = 0;
            var skipped = 0;
            var errors = new List<string>();

            using var parser = new TextFieldParser(file.OpenReadStream())
            {
                TextFieldType = FieldType.Delimited,
                HasFieldsEnclosedInQuotes = true,
                TrimWhiteSpace = false
            };
            parser.SetDelimiters(",");

            // Skip the header row and reject files without a usable header.
            var header = parser.ReadFields();
            if (header is null || header.Length < 4)
                return BadRequest("The CSV header must contain at least Date, Amount, Type and Category.");

            while (!parser.EndOfData)
            {
                string[]? cols;
                try
                {
                    cols = parser.ReadFields();
                }
                catch (MalformedLineException ex)
                {
                    errors.Add($"Line {ex.LineNumber}: invalid CSV formatting");
                    skipped++;
                    continue;
                }

                if (cols is null)
                    continue;

                var lineNumber = Math.Max(2, (int)parser.LineNumber - 1);

                if (cols.Length < 4)
                {
                    errors.Add($"Line {lineNumber}: too few columns");
                    skipped++;
                    continue;
                }

                try
                {
                    if (!DateTime.TryParseExact(cols[0].Trim(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        throw new FormatException("Date must be yyyy-MM-dd");

                    if (!decimal.TryParse(cols[1].Trim(), NumberStyles.Number,
                        CultureInfo.InvariantCulture, out var amount) || amount <= 0)
                        throw new FormatException("Amount must be a positive number");

                    var typeValue = cols[2].Trim();
                    if (string.Equals(typeValue, nameof(TransactionType.Income), StringComparison.OrdinalIgnoreCase))
                    {
                        var type = TransactionType.Income;
                        var transaction = await ImportTransactionAsync(cols, date, amount, type);
                        await AnalyzeImportedTransactionAsync(transaction);
                    }
                    else if (string.Equals(typeValue, nameof(TransactionType.Expense), StringComparison.OrdinalIgnoreCase))
                    {
                        var type = TransactionType.Expense;
                        var transaction = await ImportTransactionAsync(cols, date, amount, type);
                        await AnalyzeImportedTransactionAsync(transaction);
                    }
                    else
                    {
                        throw new FormatException("Type must be 'Income' or 'Expense'");
                    }

                    imported++;
                }
                catch (FormatException ex)
                {
                    errors.Add($"Line {lineNumber}: {ex.Message}");
                    skipped++;
                }
            }

            return Ok(new CsvImportResult(imported, skipped, errors));
        }

        private async Task<Transaction> ImportTransactionAsync(
            string[] cols, DateTime date, decimal amount, TransactionType type)
        {
            return await _repo.AddAsync(new Transaction
            {
                UserId = UserId,
                Date = date,
                Amount = amount,
                Type = type,
                Category = cols[3].Trim(),
                Description = cols.Length > 4 ? cols[4].Trim() : string.Empty,
                MerchantName = cols.Length > 5 ? cols[5].Trim() : null
            });
        }

        private async Task AnalyzeImportedTransactionAsync(Transaction transaction)
        {
            var result = await _fraudDetection.AnalyzeTransactionAsync(transaction);
            if (!result.IsSuspicious)
                return;

            transaction.RiskScore = result.RiskScore;
            transaction.IsFlagged = true;
            await _repo.UpdateAsync(transaction);

            await _fraudAlerts.AddAsync(new FraudAlert
            {
                UserId = UserId,
                TransactionId = transaction.Id,
                AlertType = string.Join(", ", result.TriggeredRules.Select(r => r.Split(':')[0])),
                Description = string.Join(" | ", result.TriggeredRules),
                RiskScore = result.RiskScore
            });
        }

        // Maps a Transaction entity to a TransactionResponse DTO
        // We never return raw entities from the API - always map to DTOs
        private static TransactionResponse Map(Transaction t) =>
            new(t.Id, t.Amount, t.Type.ToString(), t.Category, t.Description,
                t.MerchantName, t.Location, t.Date, t.RiskScore, t.IsFlagged);
    }
}