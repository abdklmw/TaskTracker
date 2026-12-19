using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using TaskTracker.Data;
using TaskTracker.Models.Prepaid;
using TaskTracker.Services;

namespace TaskTracker.Controllers
{
    [Authorize]
    public class PrepaidController : Controller
    {
        private readonly IPrepaidHoursService _prepaidService;
        private readonly ClientService _clientService;
        private readonly SetupService _setupService;
        private readonly IUserPreferenceService _preferenceService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<PrepaidController> _logger;

        public PrepaidController(
            IPrepaidHoursService prepaidService,
            ClientService clientService,
            SetupService setupService,
            IUserPreferenceService preferenceService,
            UserManager<ApplicationUser> userManager,
            ILogger<PrepaidController> logger)
        {
            _prepaidService = prepaidService;
            _clientService = clientService;
            _setupService = setupService;
            _preferenceService = preferenceService;
            _userManager = userManager;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            int? clientId = null,
            string? preset = null,
            DateTime? startDate = null,
            DateTime? endDate = null)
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
            int effectiveClientId = globalClientId != 0 ? globalClientId : (clientId ?? 0);

            if (effectiveClientId == 0)
            {
                var summaries = await _prepaidService.GetAllPrepaidClientSummariesAsync();
                return View(new PrepaidIndexViewModel
                {
                    IsAllClientsMode = true,
                    ClientSummaries = summaries
                });
            }

            var client = await _clientService.GetClientByIdAsync(effectiveClientId);
            if (client == null)
            {
                TempData["ErrorMessage"] = "Client not found.";
                return RedirectToAction(nameof(Index));
            }

            if (!client.TrackPrepaidHours)
            {
                return View(new PrepaidIndexViewModel
                {
                    IsAllClientsMode = false,
                    SelectedClient = client,
                    ClientTracksPrepaid = false
                });
            }

            // Resolve date range from preset or custom dates
            var (resolvedStart, resolvedEnd, resolvedPreset) = await ResolveDateRangeAsync(
                effectiveClientId, preset, startDate, endDate);

            int timezoneOffset = await GetUserTimezoneOffsetMinutesAsync(userId);

            var summary = await _prepaidService.GetClientSummaryAsync(effectiveClientId);
            var ledger = await _prepaidService.GetLedgerAsync(effectiveClientId, resolvedStart, resolvedEnd, timezoneOffset);
            var packs = await _prepaidService.GetPacksForClientAsync(effectiveClientId);
            var statements = await _prepaidService.GetStatementsForClientAsync(effectiveClientId);

            decimal defaultHours = client.DefaultPrepaidPackHours ?? 7m;

            var vm = new PrepaidIndexViewModel
            {
                IsAllClientsMode = false,
                SelectedClient = client,
                ClientTracksPrepaid = true,
                Summary = summary,
                Ledger = ledger,
                ActivePreset = resolvedPreset,
                StartDate = resolvedStart,
                EndDate = resolvedEnd,
                Packs = packs,
                Statements = statements,
                NewPack = new PrepaidPackFormModel
                {
                    ClientID = client.ClientID,
                    PurchaseDate = DateTime.Today,
                    HoursPurchased = defaultHours,
                    Rate = client.DefaultRate,
                    Description = $"Prepaid pack of {defaultHours:0.##} hours",
                    CreateInvoice = true,
                    IsOpeningBalance = false
                }
            };

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SelectClient(int clientId)
        {
            var userId = _userManager.GetUserId(User);
            if (!string.IsNullOrEmpty(userId))
            {
                await _preferenceService.SetPreferredClientAsync(userId, clientId);
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EnableForClient(int clientId, decimal? defaultPackHours)
        {
            var (success, error) = await _prepaidService.EnablePrepaidForClientAsync(clientId, defaultPackHours);
            if (success)
            {
                TempData["SuccessMessage"] = "Prepaid hours tracking enabled for this client.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to enable prepaid tracking.";
            }

            return RedirectToAction(nameof(Index), new { clientId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddPack(PrepaidPackFormModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = "Please check the pack details and try again.";
                return RedirectToAction(nameof(Index), new { clientId = model.ClientID });
            }

            var (success, error, pack) = await _prepaidService.AddPackAsync(model);
            if (success)
            {
                TempData["SuccessMessage"] = pack?.InvoiceID.HasValue == true
                    ? $"Added {pack.HoursPurchased:F2} prepaid hours and created Draft Invoice #{pack.InvoiceID}."
                    : $"Added {pack?.HoursPurchased:F2} prepaid hours to the ledger.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to add prepaid hour pack.";
            }

            return RedirectToAction(nameof(Index), new { clientId = model.ClientID });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditPack(PrepaidPackFormModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = "Please check the pack details and try again.";
                return RedirectToAction(nameof(Index), new { clientId = model.ClientID });
            }

            var (success, error) = await _prepaidService.UpdatePackAsync(model);
            if (success)
            {
                TempData["SuccessMessage"] = "Prepaid hour pack updated.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to update prepaid hour pack.";
            }

            return RedirectToAction(nameof(Index), new { clientId = model.ClientID });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeletePack(int id, int clientId)
        {
            var (success, error) = await _prepaidService.DeletePackAsync(id);
            if (success)
            {
                TempData["SuccessMessage"] = "Prepaid hour pack deleted.";
            }
            else
            {
                TempData["ErrorMessage"] = error ?? "Failed to delete prepaid hour pack.";
            }

            return RedirectToAction(nameof(Index), new { clientId });
        }

        [HttpGet]
        public async Task<IActionResult> PreviewStatementPdf(
            int clientId,
            DateTime? startDate = null,
            DateTime? endDate = null,
            string? notes = null)
        {
            var userId = _userManager.GetUserId(User) ?? "";
            var client = await _clientService.GetClientByIdAsync(clientId);
            if (client == null)
            {
                return NotFound();
            }

            var effectiveEnd = (endDate ?? DateTime.Today).Date;
            var pdfBytes = await _prepaidService.GenerateStatementPdfAsync(clientId, startDate, effectiveEnd, notes, userId);

            var safeName = client.Name.Replace(" ", "_");
            Response.Headers.ContentDisposition = $"inline; filename=\"PrepaidStatement_{safeName}_{effectiveEnd:yyyyMMdd}.pdf\"";
            return File(pdfBytes, "application/pdf");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendStatement(
            int clientId,
            DateTime? startDate = null,
            DateTime? endDate = null,
            string? notes = null,
            bool sendEmail = true)
        {
            var userId = _userManager.GetUserId(User) ?? "";
            var client = await _clientService.GetClientByIdAsync(clientId);
            if (client == null)
            {
                return NotFound();
            }

            var (success, message, statement, pdfBytes, emailSent) = await _prepaidService.CreateAndSendStatementAsync(
                clientId, startDate, endDate, notes, userId, sendEmail);

            if (!success)
            {
                TempData["ErrorMessage"] = message ?? "Failed to generate statement.";
                return RedirectToAction(nameof(Index), new { clientId });
            }

            if (emailSent)
            {
                TempData["SuccessMessage"] = "Prepaid hours statement saved and emailed to the client.";
                return RedirectToAction(nameof(Index), new { clientId });
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                TempData["WarningMessage"] = message;
            }
            else
            {
                TempData["SuccessMessage"] = "Prepaid hours statement saved.";
            }

            if (pdfBytes != null && pdfBytes.Length > 0)
            {
                var safeName = client.Name.Replace(" ", "_");
                var fileEnd = statement?.EndDate ?? DateTime.Today;
                return File(pdfBytes, "application/pdf", $"PrepaidStatement_{safeName}_{fileEnd:yyyyMMdd}.pdf");
            }

            return RedirectToAction(nameof(Index), new { clientId });
        }

        [HttpGet]
        public async Task<IActionResult> DownloadStatementPdf(int id)
        {
            var statement = await _prepaidService.GetStatementByIdAsync(id);
            if (statement == null)
            {
                return NotFound();
            }

            var userId = _userManager.GetUserId(User) ?? "";
            var pdfBytes = await _prepaidService.GenerateStatementPdfAsync(
                statement.ClientID, statement.StartDate, statement.EndDate, statement.Notes, userId);

            var safeName = (statement.Client?.Name ?? "Client").Replace(" ", "_");
            return File(pdfBytes, "application/pdf", $"PrepaidStatement_{safeName}_{statement.EndDate:yyyyMMdd}.pdf");
        }

        private async Task<(DateTime? StartDate, DateTime EndDate, string Preset)> ResolveDateRangeAsync(
            int clientId,
            string? preset,
            DateTime? startDate,
            DateTime? endDate)
        {
            var today = DateTime.Today;

            if (string.IsNullOrWhiteSpace(preset))
            {
                if (startDate.HasValue || endDate.HasValue)
                {
                    return (startDate?.Date, (endDate ?? today).Date, "custom");
                }
                return await _prepaidService.GetDefaultStatementRangeAsync(clientId);
            }

            switch (preset.Trim().ToLowerInvariant())
            {
                case "since_last":
                    return await _prepaidService.GetDefaultStatementRangeAsync(clientId);
                case "this_month":
                    return (new DateTime(today.Year, today.Month, 1), today, "this_month");
                case "last_month":
                    var firstOfThisMonth = new DateTime(today.Year, today.Month, 1);
                    var firstOfLastMonth = firstOfThisMonth.AddMonths(-1);
                    var lastOfLastMonth = firstOfThisMonth.AddDays(-1);
                    return (firstOfLastMonth, lastOfLastMonth, "last_month");
                case "last_30":
                    return (today.AddDays(-30), today, "last_30");
                case "all_time":
                    return (null, today, "all_time");
                default:
                    return (startDate?.Date, (endDate ?? today).Date, "custom");
            }
        }

        private async Task<int> GetUserTimezoneOffsetMinutesAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (string.IsNullOrEmpty(user?.TimeZoneId))
            {
                return 0;
            }

            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(user.TimeZoneId);
                return (int)tz.GetUtcOffset(DateTime.UtcNow).TotalMinutes;
            }
            catch (TimeZoneNotFoundException)
            {
                _logger.LogWarning("Invalid TimeZoneId {TimeZoneId} for user {UserId}", user.TimeZoneId, userId);
                return 0;
            }
        }
    }
}
