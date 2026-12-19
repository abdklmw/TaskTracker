using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Logging;
using TaskTracker.Data;
using TaskTracker.Models.Expense;
using TaskTracker.Services;

namespace TaskTracker.Controllers
{
    [Authorize]
    public class RecurringExpensesController : Controller
    {
        private readonly IRecurringExpenseService _recurringService;
        private readonly ClientService _clientService;
        private readonly ProductService _productService;
        private readonly SetupService _setupService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<RecurringExpensesController> _logger;

        public RecurringExpensesController(
            IRecurringExpenseService recurringService,
            ClientService clientService,
            ProductService productService,
            SetupService setupService,
            UserManager<ApplicationUser> userManager,
            ILogger<RecurringExpensesController> logger)
        {
            _recurringService = recurringService;
            _clientService = clientService;
            _productService = productService;
            _setupService = setupService;
            _userManager = userManager;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId))
            {
                return RedirectToAction("Login", "Account");
            }

            var setupResult = await _setupService.CheckSetupAsync(userId);
            if (setupResult != null)
            {
                return setupResult;
            }

            int globalClientId = (int)(ViewData["GlobalClientId"] ?? 0);
            var schedules = await _recurringService.GetSchedulesAsync(globalClientId);
            var today = DateTime.Today;

            var vm = new RecurringExpensesIndexViewModel
            {
                Schedules = schedules,
                SelectedClientID = globalClientId,
                ClientName = ViewData["GlobalClientName"] as string,
                ActiveCount = schedules.Count(s => s.IsActive),
                PausedCount = schedules.Count(s => !s.IsActive),
                DueCount = schedules.Count(s => s.IsActive && s.NextDueDate.Date <= today && (!s.EndDate.HasValue || s.NextDueDate.Date <= s.EndDate.Value.Date)),
                NewSchedule = new RecurringExpense
                {
                    ClientID = globalClientId,
                    Quantity = 1m,
                    Frequency = "Yearly",
                    IntervalCount = 1,
                    NextDueDate = today,
                    IsActive = true
                }
            };

            ViewBag.ClientList = new SelectList(await _clientService.GetClientDropdownAsync(globalClientId), "Value", "Text", globalClientId);
            ViewBag.ProductList = await _productService.GetProductDropdownAsync();

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            [Bind("ClientID,ProductID,Description,UnitAmount,Quantity,Frequency,IntervalCount,NextDueDate,EndDate,Notes")] RecurringExpense schedule)
        {
            schedule.IsActive = true;

            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = string.Join("; ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
                return RedirectToAction(nameof(Index));
            }

            var (success, error, _) = await _recurringService.CreateAsync(schedule);
            if (success)
            {
                TempData["SuccessMessage"] = "Recurring expense schedule created.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to create recurring expense schedule.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            [Bind("RecurringExpenseID,ClientID,ProductID,Description,UnitAmount,Quantity,Frequency,IntervalCount,NextDueDate,EndDate,IsActive,Notes")] RecurringExpense schedule)
        {
            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = string.Join("; ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
                return RedirectToAction(nameof(Index));
            }

            var (success, error) = await _recurringService.UpdateAsync(schedule);
            if (success)
            {
                TempData["SuccessMessage"] = "Recurring expense schedule updated.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to update recurring expense schedule.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(int id)
        {
            var (success, error, newState) = await _recurringService.ToggleActiveAsync(id);
            if (success)
            {
                TempData["SuccessMessage"] = newState ? "Recurring schedule resumed." : "Recurring schedule paused.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to update schedule status.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GenerateNow(int id)
        {
            var (success, message, created) = await _recurringService.GenerateNowAsync(id);
            if (success)
            {
                TempData["SuccessMessage"] = created != null
                    ? $"Created unbilled expense for {created.ExpenseDate:MMM dd, yyyy} (${created.TotalAmount:N2})."
                    : (message ?? "Schedule advanced.");
            }
            else
            {
                TempData["ErrorMessage"] = message ?? "Failed to generate expense.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GenerateDue()
        {
            try
            {
                int created = await _recurringService.GenerateDueExpensesAsync();
                TempData["SuccessMessage"] = created > 0
                    ? $"Generated {created} due unbilled expense(s)."
                    : "No recurring expenses are currently due.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating due recurring expenses.");
                TempData["ErrorMessage"] = "An error occurred while generating due expenses.";
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var (success, error) = await _recurringService.DeleteAsync(id);
            if (success)
            {
                TempData["SuccessMessage"] = "Recurring schedule deleted. Past generated expenses were kept.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to delete recurring schedule.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
