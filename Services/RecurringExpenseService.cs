using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TaskTracker.Data;
using TaskTracker.Models.Expense;

namespace TaskTracker.Services
{
    public interface IRecurringExpenseService
    {
        Task<List<RecurringExpense>> GetSchedulesAsync(int clientFilter = 0);
        Task<RecurringExpense?> GetScheduleByIdAsync(int id);
        Task<(bool Success, string? ErrorMessage, RecurringExpense? Schedule)> CreateAsync(RecurringExpense schedule);
        Task<(bool Success, string? ErrorMessage)> UpdateAsync(RecurringExpense schedule);
        Task<(bool Success, string? ErrorMessage, bool NewState)> ToggleActiveAsync(int id);
        Task<(bool Success, string? ErrorMessage)> DeleteAsync(int id);
        DateTime CalculateNextDate(DateTime current, string frequency, int intervalCount);
        Task<int> GenerateDueExpensesAsync(DateTime? asOfDate = null, CancellationToken cancellationToken = default);
        Task<(bool Success, string? ErrorMessage, Expense? CreatedExpense)> GenerateNowAsync(int recurringExpenseId);
    }

    public class RecurringExpenseService : IRecurringExpenseService
    {
        private const int MaxCatchupPeriodsPerRun = 24;
        private static readonly HashSet<string> ValidFrequencies = new(StringComparer.OrdinalIgnoreCase)
        {
            "Monthly",
            "Quarterly",
            "Yearly"
        };

        private readonly AppDbContext _context;
        private readonly ILogger<RecurringExpenseService> _logger;

        public RecurringExpenseService(
            AppDbContext context,
            ILogger<RecurringExpenseService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public async Task<List<RecurringExpense>> GetSchedulesAsync(int clientFilter = 0)
        {
            var query = _context.RecurringExpenses
                .AsNoTracking()
                .Include(r => r.Client)
                .Include(r => r.Product)
                .AsQueryable();

            if (clientFilter != 0)
            {
                query = query.Where(r => r.ClientID == clientFilter);
            }

            return await query
                .OrderByDescending(r => r.IsActive)
                .ThenBy(r => r.NextDueDate)
                .ThenBy(r => r.Client != null ? r.Client.Name : "")
                .ToListAsync();
        }

        public async Task<RecurringExpense?> GetScheduleByIdAsync(int id)
        {
            return await _context.RecurringExpenses
                .Include(r => r.Client)
                .Include(r => r.Product)
                .FirstOrDefaultAsync(r => r.RecurringExpenseID == id);
        }

        public async Task<(bool Success, string? ErrorMessage, RecurringExpense? Schedule)> CreateAsync(RecurringExpense schedule)
        {
            var validationError = ValidateSchedule(schedule);
            if (validationError != null)
            {
                return (false, validationError, null);
            }

            schedule.Frequency = NormalizeFrequency(schedule.Frequency);
            schedule.Description = schedule.Description.Trim();
            schedule.Notes = string.IsNullOrWhiteSpace(schedule.Notes) ? null : schedule.Notes.Trim();
            schedule.NextDueDate = schedule.NextDueDate.Date;
            schedule.EndDate = schedule.EndDate?.Date;
            schedule.LastGeneratedDate = schedule.LastGeneratedDate?.Date;
            schedule.CreatedDate = DateTime.UtcNow;

            _context.RecurringExpenses.Add(schedule);
            await _context.SaveChangesAsync();

            return (true, null, schedule);
        }

        public async Task<(bool Success, string? ErrorMessage)> UpdateAsync(RecurringExpense schedule)
        {
            var validationError = ValidateSchedule(schedule);
            if (validationError != null)
            {
                return (false, validationError);
            }

            var existing = await _context.RecurringExpenses.FindAsync(schedule.RecurringExpenseID);
            if (existing == null)
            {
                return (false, "Recurring expense schedule not found.");
            }

            existing.ClientID = schedule.ClientID;
            existing.ProductID = schedule.ProductID;
            existing.Description = schedule.Description.Trim();
            existing.UnitAmount = schedule.UnitAmount;
            existing.Quantity = schedule.Quantity;
            existing.Frequency = NormalizeFrequency(schedule.Frequency);
            existing.IntervalCount = schedule.IntervalCount;
            existing.NextDueDate = schedule.NextDueDate.Date;
            existing.EndDate = schedule.EndDate?.Date;
            existing.IsActive = schedule.IsActive;
            existing.Notes = string.IsNullOrWhiteSpace(schedule.Notes) ? null : schedule.Notes.Trim();

            await _context.SaveChangesAsync();
            return (true, null);
        }

        public async Task<(bool Success, string? ErrorMessage, bool NewState)> ToggleActiveAsync(int id)
        {
            var existing = await _context.RecurringExpenses.FindAsync(id);
            if (existing == null)
            {
                return (false, "Recurring expense schedule not found.", false);
            }

            existing.IsActive = !existing.IsActive;
            await _context.SaveChangesAsync();
            return (true, null, existing.IsActive);
        }

        public async Task<(bool Success, string? ErrorMessage)> DeleteAsync(int id)
        {
            var existing = await _context.RecurringExpenses.FindAsync(id);
            if (existing == null)
            {
                return (false, "Recurring expense schedule not found.");
            }

            // Unlink generated expenses so past expense history stays intact
            var linkedExpenses = await _context.Expenses
                .Where(e => e.RecurringExpenseID == id)
                .ToListAsync();

            foreach (var expense in linkedExpenses)
            {
                expense.RecurringExpenseID = null;
            }

            _context.RecurringExpenses.Remove(existing);
            await _context.SaveChangesAsync();
            return (true, null);
        }

        public DateTime CalculateNextDate(DateTime current, string frequency, int intervalCount)
        {
            int interval = Math.Max(1, intervalCount);
            string normalized = NormalizeFrequency(frequency);
            return normalized switch
            {
                "Monthly" => current.Date.AddMonths(interval),
                "Quarterly" => current.Date.AddMonths(3 * interval),
                _ => current.Date.AddYears(interval)
            };
        }

        public async Task<int> GenerateDueExpensesAsync(DateTime? asOfDate = null, CancellationToken cancellationToken = default)
        {
            var today = (asOfDate ?? DateTime.Today).Date;

            var dueSchedules = await _context.RecurringExpenses
                .Where(r => r.IsActive && r.NextDueDate <= today && (r.EndDate == null || r.NextDueDate <= r.EndDate))
                .OrderBy(r => r.NextDueDate)
                .ToListAsync(cancellationToken);

            if (!dueSchedules.Any())
            {
                return 0;
            }

            int createdCount = 0;

            foreach (var schedule in dueSchedules)
            {
                int iterations = 0;

                while (schedule.IsActive
                    && schedule.NextDueDate.Date <= today
                    && (!schedule.EndDate.HasValue || schedule.NextDueDate.Date <= schedule.EndDate.Value.Date)
                    && iterations < MaxCatchupPeriodsPerRun)
                {
                    var dueDate = schedule.NextDueDate.Date;

                    bool alreadyExists = await _context.Expenses.AnyAsync(
                        e => e.RecurringExpenseID == schedule.RecurringExpenseID && e.ExpenseDate == dueDate,
                        cancellationToken);

                    if (!alreadyExists)
                    {
                        var expense = new Expense
                        {
                            ClientID = schedule.ClientID,
                            ProductID = schedule.ProductID,
                            Description = schedule.Description,
                            UnitAmount = schedule.UnitAmount,
                            Quantity = schedule.Quantity,
                            TotalAmount = schedule.UnitAmount * schedule.Quantity,
                            ExpenseDate = dueDate,
                            RecurringExpenseID = schedule.RecurringExpenseID,
                            InvoicedDate = null,
                            InvoiceSent = null,
                            PaidDate = null
                        };

                        _context.Expenses.Add(expense);
                        createdCount++;
                    }
                    else
                    {
                        _logger.LogInformation(
                            "Skipped duplicate recurring expense generation for schedule {ScheduleId} on {DueDate:yyyy-MM-dd}.",
                            schedule.RecurringExpenseID, dueDate);
                    }

                    schedule.LastGeneratedDate = dueDate;
                    schedule.NextDueDate = CalculateNextDate(dueDate, schedule.Frequency, schedule.IntervalCount);

                    if (schedule.EndDate.HasValue && schedule.NextDueDate.Date > schedule.EndDate.Value.Date)
                    {
                        schedule.IsActive = false;
                    }

                    iterations++;
                }

                if (iterations >= MaxCatchupPeriodsPerRun)
                {
                    _logger.LogWarning(
                        "Recurring expense schedule {ScheduleId} hit max catch-up limit ({Limit}) in a single run.",
                        schedule.RecurringExpenseID, MaxCatchupPeriodsPerRun);
                }
            }

            await _context.SaveChangesAsync(cancellationToken);

            if (createdCount > 0)
            {
                _logger.LogInformation("Generated {Count} unbilled recurring expense(s) as of {Today:yyyy-MM-dd}.", createdCount, today);
            }

            return createdCount;
        }

        public async Task<(bool Success, string? ErrorMessage, Expense? CreatedExpense)> GenerateNowAsync(int recurringExpenseId)
        {
            var schedule = await _context.RecurringExpenses.FindAsync(recurringExpenseId);
            if (schedule == null)
            {
                return (false, "Recurring expense schedule not found.", null);
            }

            var dueDate = schedule.NextDueDate.Date;

            if (schedule.EndDate.HasValue && dueDate > schedule.EndDate.Value.Date)
            {
                schedule.IsActive = false;
                await _context.SaveChangesAsync();
                return (false, "This schedule has already passed its end date.", null);
            }

            bool alreadyExists = await _context.Expenses.AnyAsync(
                e => e.RecurringExpenseID == schedule.RecurringExpenseID && e.ExpenseDate == dueDate);

            Expense? created = null;

            if (!alreadyExists)
            {
                created = new Expense
                {
                    ClientID = schedule.ClientID,
                    ProductID = schedule.ProductID,
                    Description = schedule.Description,
                    UnitAmount = schedule.UnitAmount,
                    Quantity = schedule.Quantity,
                    TotalAmount = schedule.UnitAmount * schedule.Quantity,
                    ExpenseDate = dueDate,
                    RecurringExpenseID = schedule.RecurringExpenseID,
                    InvoicedDate = null,
                    InvoiceSent = null,
                    PaidDate = null
                };

                _context.Expenses.Add(created);
            }

            schedule.LastGeneratedDate = dueDate;
            schedule.NextDueDate = CalculateNextDate(dueDate, schedule.Frequency, schedule.IntervalCount);

            if (schedule.EndDate.HasValue && schedule.NextDueDate.Date > schedule.EndDate.Value.Date)
            {
                schedule.IsActive = false;
            }

            await _context.SaveChangesAsync();

            if (alreadyExists)
            {
                return (true, $"An expense for {dueDate:MMM dd, yyyy} already existed; advanced Next Due Date to {schedule.NextDueDate:MMM dd, yyyy}.", null);
            }

            return (true, null, created);
        }

        private static string NormalizeFrequency(string? frequency)
        {
            if (string.Equals(frequency, "Monthly", StringComparison.OrdinalIgnoreCase)) return "Monthly";
            if (string.Equals(frequency, "Quarterly", StringComparison.OrdinalIgnoreCase)) return "Quarterly";
            return "Yearly";
        }

        private static string? ValidateSchedule(RecurringExpense schedule)
        {
            if (schedule.ClientID <= 0) return "Please select a client.";
            if (schedule.ProductID <= 0) return "Please select a product.";
            if (string.IsNullOrWhiteSpace(schedule.Description)) return "Description is required.";
            if (schedule.Quantity <= 0m) return "Quantity must be greater than 0.";
            if (schedule.IntervalCount < 1) return "Interval must be at least 1.";
            if (string.IsNullOrWhiteSpace(schedule.Frequency) || !ValidFrequencies.Contains(schedule.Frequency))
            {
                return "Frequency must be Monthly, Quarterly, or Yearly.";
            }
            if (schedule.EndDate.HasValue && schedule.EndDate.Value.Date < schedule.NextDueDate.Date)
            {
                return "End Date cannot be earlier than Next Due Date.";
            }
            return null;
        }
    }
}
