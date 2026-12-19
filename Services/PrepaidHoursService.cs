using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using iText.Html2pdf;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Layout;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TaskTracker.Data;
using TaskTracker.Models.Expense;
using TaskTracker.Models.Invoice;
using TaskTracker.Models.Prepaid;
using TaskTracker.Models.Product;

namespace TaskTracker.Services
{
    public interface IPrepaidHoursService
    {
        Task<decimal> GetBalanceAsync(int clientId);
        Task<List<int>> GetPrepaidClientIdsAsync();
        Task<PrepaidClientSummaryViewModel?> GetClientSummaryAsync(int clientId);
        Task<List<PrepaidClientSummaryViewModel>> GetAllPrepaidClientSummariesAsync();
        Task<PrepaidLedgerResult> GetLedgerAsync(int clientId, DateTime? startDate, DateTime? endDate, int timezoneOffsetMinutes = 0);
        Task<List<PrepaidHourPack>> GetPacksForClientAsync(int clientId);
        Task<PrepaidHourPack?> GetPackByIdAsync(int packId);
        Task<(bool Success, string? ErrorMessage, PrepaidHourPack? Pack)> AddPackAsync(PrepaidPackFormModel model);
        Task<(bool Success, string? ErrorMessage)> UpdatePackAsync(PrepaidPackFormModel model);
        Task<(bool Success, string? ErrorMessage)> DeletePackAsync(int packId);
        Task<List<PrepaidStatement>> GetStatementsForClientAsync(int clientId);
        Task<PrepaidStatement?> GetStatementByIdAsync(int statementId);
        Task<(DateTime? StartDate, DateTime EndDate, string Preset)> GetDefaultStatementRangeAsync(int clientId);
        Task<byte[]> GenerateStatementPdfAsync(int clientId, DateTime? startDate, DateTime? endDate, string? notes, string userId);
        Task<(bool Success, string? ErrorMessage, PrepaidStatement? Statement, byte[]? PdfBytes, bool EmailSent)> CreateAndSendStatementAsync(
            int clientId, DateTime? startDate, DateTime? endDate, string? notes, string userId, bool sendEmail);
        Task<(bool Success, string? ErrorMessage)> EnablePrepaidForClientAsync(int clientId, decimal? defaultPackHours);
    }

    public class PrepaidHoursService : IPrepaidHoursService
    {
        private const string PrepaidProductSku = "PREPAID-HRS";

        private readonly AppDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEmailService _emailService;
        private readonly ILogger<PrepaidHoursService> _logger;

        public PrepaidHoursService(
            AppDbContext context,
            UserManager<ApplicationUser> userManager,
            IEmailService emailService,
            ILogger<PrepaidHoursService> logger)
        {
            _context = context;
            _userManager = userManager;
            _emailService = emailService;
            _logger = logger;
        }

        public async Task<decimal> GetBalanceAsync(int clientId)
        {
            var purchased = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Where(p => p.ClientID == clientId)
                .SumAsync(p => (decimal?)p.HoursPurchased) ?? 0m;

            var used = await _context.TimeEntries
                .AsNoTracking()
                .Where(t => t.ClientID == clientId && t.UsePrepaidHours && t.HoursSpent != null)
                .SumAsync(t => t.HoursSpent) ?? 0m;

            return purchased - used;
        }

        public async Task<List<int>> GetPrepaidClientIdsAsync()
        {
            return await _context.Clients
                .AsNoTracking()
                .Where(c => c.TrackPrepaidHours)
                .Select(c => c.ClientID)
                .ToListAsync();
        }

        public async Task<PrepaidClientSummaryViewModel?> GetClientSummaryAsync(int clientId)
        {
            var client = await _context.Clients
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ClientID == clientId);

            if (client == null)
            {
                return null;
            }

            var totalPurchased = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Where(p => p.ClientID == clientId)
                .SumAsync(p => (decimal?)p.HoursPurchased) ?? 0m;

            var totalUsed = await _context.TimeEntries
                .AsNoTracking()
                .Where(t => t.ClientID == clientId && t.UsePrepaidHours && t.HoursSpent != null)
                .SumAsync(t => t.HoursSpent) ?? 0m;

            var unpaidPackInvoiceCount = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Include(p => p.Invoice)
                .Where(p => p.ClientID == clientId
                    && p.InvoiceID != null
                    && p.Invoice != null
                    && p.Invoice.Status != InvoiceStatus.Paid
                    && p.Invoice.Status != InvoiceStatus.Canceled)
                .CountAsync();

            var lastStatement = await _context.PrepaidStatements
                .AsNoTracking()
                .Where(s => s.ClientID == clientId)
                .OrderByDescending(s => s.EndDate)
                .ThenByDescending(s => s.CreatedDate)
                .FirstOrDefaultAsync();

            return new PrepaidClientSummaryViewModel
            {
                ClientID = client.ClientID,
                ClientName = client.Name,
                DefaultRate = client.DefaultRate,
                DefaultPrepaidPackHours = client.DefaultPrepaidPackHours,
                TotalPurchased = totalPurchased,
                TotalUsed = totalUsed,
                RemainingHours = totalPurchased - totalUsed,
                UnpaidPackInvoiceCount = unpaidPackInvoiceCount,
                LastStatementDate = lastStatement?.SentDate ?? lastStatement?.CreatedDate,
                LastStatementEndDate = lastStatement?.EndDate
            };
        }

        public async Task<List<PrepaidClientSummaryViewModel>> GetAllPrepaidClientSummariesAsync()
        {
            var clients = await _context.Clients
                .AsNoTracking()
                .Where(c => c.TrackPrepaidHours)
                .OrderBy(c => c.Name)
                .ToListAsync();

            if (!clients.Any())
            {
                return new List<PrepaidClientSummaryViewModel>();
            }

            var clientIds = clients.Select(c => c.ClientID).ToList();

            var purchasedByClient = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Where(p => clientIds.Contains(p.ClientID))
                .GroupBy(p => p.ClientID)
                .Select(g => new { ClientID = g.Key, Total = g.Sum(p => p.HoursPurchased) })
                .ToDictionaryAsync(x => x.ClientID, x => x.Total);

            var usedByClient = await _context.TimeEntries
                .AsNoTracking()
                .Where(t => clientIds.Contains(t.ClientID) && t.UsePrepaidHours && t.HoursSpent != null)
                .GroupBy(t => t.ClientID)
                .Select(g => new { ClientID = g.Key, Total = g.Sum(t => t.HoursSpent ?? 0m) })
                .ToDictionaryAsync(x => x.ClientID, x => x.Total);

            var unpaidCounts = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Include(p => p.Invoice)
                .Where(p => clientIds.Contains(p.ClientID)
                    && p.InvoiceID != null
                    && p.Invoice != null
                    && p.Invoice.Status != InvoiceStatus.Paid
                    && p.Invoice.Status != InvoiceStatus.Canceled)
                .GroupBy(p => p.ClientID)
                .Select(g => new { ClientID = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.ClientID, x => x.Count);

            var lastStatements = await _context.PrepaidStatements
                .AsNoTracking()
                .Where(s => clientIds.Contains(s.ClientID))
                .GroupBy(s => s.ClientID)
                .Select(g => g.OrderByDescending(s => s.EndDate).ThenByDescending(s => s.CreatedDate).First())
                .ToListAsync();

            var lastStatementMap = lastStatements.ToDictionary(s => s.ClientID);

            var results = new List<PrepaidClientSummaryViewModel>();
            foreach (var client in clients)
            {
                var purchased = purchasedByClient.GetValueOrDefault(client.ClientID, 0m);
                var used = usedByClient.GetValueOrDefault(client.ClientID, 0m);
                lastStatementMap.TryGetValue(client.ClientID, out var lastStmt);

                results.Add(new PrepaidClientSummaryViewModel
                {
                    ClientID = client.ClientID,
                    ClientName = client.Name,
                    DefaultRate = client.DefaultRate,
                    DefaultPrepaidPackHours = client.DefaultPrepaidPackHours,
                    TotalPurchased = purchased,
                    TotalUsed = used,
                    RemainingHours = purchased - used,
                    UnpaidPackInvoiceCount = unpaidCounts.GetValueOrDefault(client.ClientID, 0),
                    LastStatementDate = lastStmt?.SentDate ?? lastStmt?.CreatedDate,
                    LastStatementEndDate = lastStmt?.EndDate
                });
            }

            return results;
        }

        public async Task<PrepaidLedgerResult> GetLedgerAsync(
            int clientId,
            DateTime? startDate,
            DateTime? endDate,
            int timezoneOffsetMinutes = 0)
        {
            var client = await _context.Clients
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ClientID == clientId);

            var result = new PrepaidLedgerResult
            {
                ClientID = clientId,
                ClientName = client?.Name ?? "Unknown Client",
                StartDate = startDate?.Date,
                EndDate = endDate?.Date
            };

            var packs = await _context.PrepaidHourPacks
                .AsNoTracking()
                .Where(p => p.ClientID == clientId)
                .ToListAsync();

            var timeEntries = await _context.TimeEntries
                .AsNoTracking()
                .Include(t => t.Project)
                .Where(t => t.ClientID == clientId && t.UsePrepaidHours && t.HoursSpent != null)
                .ToListAsync();

            var allItems = new List<(DateTime Date, int TypeOrder, int SortId, PrepaidLedgerRowViewModel Row)>();

            foreach (var pack in packs)
            {
                allItems.Add((
                    pack.PurchaseDate.Date,
                    0, // Packs appear before time entries on the same date
                    pack.PrepaidHourPackID,
                    new PrepaidLedgerRowViewModel
                    {
                        Date = pack.PurchaseDate.Date,
                        Type = "Pack",
                        Description = pack.Description,
                        HoursDelta = pack.HoursPurchased,
                        PackID = pack.PrepaidHourPackID,
                        InvoiceID = pack.InvoiceID
                    }
                ));
            }

            foreach (var te in timeEntries)
            {
                var localDate = te.StartDateTime.AddMinutes(timezoneOffsetMinutes).Date;
                var hours = te.HoursSpent ?? 0m;
                allItems.Add((
                    localDate,
                    1,
                    te.TimeEntryID,
                    new PrepaidLedgerRowViewModel
                    {
                        Date = localDate,
                        Type = "Time",
                        ProjectName = te.Project?.Name,
                        Description = string.IsNullOrWhiteSpace(te.Description) ? "(No description)" : te.Description,
                        HoursDelta = -hours,
                        TimeEntryID = te.TimeEntryID
                    }
                ));
            }

            var ordered = allItems
                .OrderBy(x => x.Date)
                .ThenBy(x => x.TypeOrder)
                .ThenBy(x => x.SortId)
                .ToList();

            decimal openingBalance = 0m;
            decimal hoursAdded = 0m;
            decimal hoursUsed = 0m;

            var start = startDate?.Date;
            var end = endDate?.Date;

            var inRangeRows = new List<PrepaidLedgerRowViewModel>();

            foreach (var item in ordered)
            {
                if (start.HasValue && item.Date < start.Value)
                {
                    openingBalance += item.Row.HoursDelta;
                    continue;
                }

                if (end.HasValue && item.Date > end.Value)
                {
                    continue;
                }

                inRangeRows.Add(item.Row);
            }

            decimal running = openingBalance;
            foreach (var row in inRangeRows)
            {
                running += row.HoursDelta;
                row.RunningBalance = running;

                if (row.Type == "Pack")
                {
                    hoursAdded += row.HoursDelta;
                }
                else
                {
                    hoursUsed += Math.Abs(row.HoursDelta);
                }
            }

            result.OpeningBalance = openingBalance;
            result.HoursAdded = hoursAdded;
            result.HoursUsed = hoursUsed;
            result.ClosingBalance = running;
            result.Rows = inRangeRows;

            return result;
        }

        public async Task<List<PrepaidHourPack>> GetPacksForClientAsync(int clientId)
        {
            return await _context.PrepaidHourPacks
                .AsNoTracking()
                .Include(p => p.Invoice)
                .Where(p => p.ClientID == clientId)
                .OrderByDescending(p => p.PurchaseDate)
                .ThenByDescending(p => p.PrepaidHourPackID)
                .ToListAsync();
        }

        public async Task<PrepaidHourPack?> GetPackByIdAsync(int packId)
        {
            return await _context.PrepaidHourPacks
                .Include(p => p.Invoice)
                .FirstOrDefaultAsync(p => p.PrepaidHourPackID == packId);
        }

        public async Task<(bool Success, string? ErrorMessage, PrepaidHourPack? Pack)> AddPackAsync(PrepaidPackFormModel model)
        {
            if (model.ClientID <= 0)
            {
                return (false, "Invalid client selected.", null);
            }

            if (model.HoursPurchased == 0m)
            {
                return (false, "Hours must be non-zero.", null);
            }

            if (model.Rate < 0m)
            {
                return (false, "Rate cannot be negative.", null);
            }

            if (string.IsNullOrWhiteSpace(model.Description))
            {
                return (false, "Description is required.", null);
            }

            var client = await _context.Clients.FindAsync(model.ClientID);
            if (client == null)
            {
                return (false, "Client not found.", null);
            }

            try
            {
                int? invoiceId = null;

                if (model.CreateInvoice && !model.IsOpeningBalance && model.HoursPurchased > 0m)
                {
                    // Ensure reusable Prepaid Hours product exists
                    var product = await _context.Products
                        .FirstOrDefaultAsync(p => p.ProductSku == PrepaidProductSku);

                    if (product == null)
                    {
                        product = new Product
                        {
                            Name = "Prepaid Hours",
                            ProductSku = PrepaidProductSku,
                            Description = "Prepaid Consulting Hours",
                            UnitPrice = model.Rate
                        };
                        _context.Products.Add(product);
                        await _context.SaveChangesAsync();
                    }

                    decimal totalAmount = model.HoursPurchased * model.Rate;

                    var invoice = new Invoice
                    {
                        ClientID = model.ClientID,
                        InvoiceDate = DateTime.Today,
                        TotalAmount = totalAmount,
                        Status = InvoiceStatus.Draft
                    };
                    _context.Invoices.Add(invoice);
                    await _context.SaveChangesAsync();

                    var invoiceExpense = new InvoiceExpense
                    {
                        InvoiceID = invoice.InvoiceID,
                        ProductID = product.ProductID,
                        ProductInvoiceDate = DateOnly.FromDateTime(model.PurchaseDate.Date),
                        Quantity = model.HoursPurchased,
                        UnitAmount = model.Rate,
                        Description = model.Description.Trim()
                    };
                    _context.InvoiceExpenses.Add(invoiceExpense);

                    // Create a matching billed Expense record for visibility on the Expenses tab
                    var expense = new Expense
                    {
                        ClientID = model.ClientID,
                        ProductID = product.ProductID,
                        Description = model.Description.Trim(),
                        UnitAmount = model.Rate,
                        Quantity = model.HoursPurchased,
                        TotalAmount = totalAmount,
                        ExpenseDate = model.PurchaseDate.Date,
                        InvoicedDate = DateTime.Today
                    };
                    _context.Expenses.Add(expense);

                    await _context.SaveChangesAsync();
                    invoiceId = invoice.InvoiceID;
                }

                var pack = new PrepaidHourPack
                {
                    ClientID = model.ClientID,
                    PurchaseDate = model.PurchaseDate.Date,
                    HoursPurchased = model.HoursPurchased,
                    Rate = model.IsOpeningBalance ? 0m : model.Rate,
                    Description = model.Description.Trim(),
                    Notes = string.IsNullOrWhiteSpace(model.Notes) ? null : model.Notes.Trim(),
                    InvoiceID = invoiceId,
                    CreatedDate = DateTime.UtcNow
                };

                _context.PrepaidHourPacks.Add(pack);
                await _context.SaveChangesAsync();

                return (true, null, pack);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding prepaid hour pack for client {ClientId}", model.ClientID);
                return (false, "An error occurred while adding the prepaid hour pack.", null);
            }
        }

        public async Task<(bool Success, string? ErrorMessage)> UpdatePackAsync(PrepaidPackFormModel model)
        {
            if (!model.PrepaidHourPackID.HasValue)
            {
                return (false, "Pack ID is required.");
            }

            if (model.HoursPurchased == 0m)
            {
                return (false, "Hours must be non-zero.");
            }

            if (model.Rate < 0m)
            {
                return (false, "Rate cannot be negative.");
            }

            if (string.IsNullOrWhiteSpace(model.Description))
            {
                return (false, "Description is required.");
            }

            var existing = await _context.PrepaidHourPacks.FindAsync(model.PrepaidHourPackID.Value);
            if (existing == null)
            {
                return (false, "Prepaid hour pack not found.");
            }

            existing.PurchaseDate = model.PurchaseDate.Date;
            existing.HoursPurchased = model.HoursPurchased;
            existing.Rate = model.Rate;
            existing.Description = model.Description.Trim();
            existing.Notes = string.IsNullOrWhiteSpace(model.Notes) ? null : model.Notes.Trim();

            await _context.SaveChangesAsync();
            return (true, null);
        }

        public async Task<(bool Success, string? ErrorMessage)> DeletePackAsync(int packId)
        {
            var pack = await _context.PrepaidHourPacks.FindAsync(packId);
            if (pack == null)
            {
                return (false, "Prepaid hour pack not found.");
            }

            _context.PrepaidHourPacks.Remove(pack);
            await _context.SaveChangesAsync();
            return (true, null);
        }

        public async Task<List<PrepaidStatement>> GetStatementsForClientAsync(int clientId)
        {
            return await _context.PrepaidStatements
                .AsNoTracking()
                .Where(s => s.ClientID == clientId)
                .OrderByDescending(s => s.EndDate)
                .ThenByDescending(s => s.CreatedDate)
                .ToListAsync();
        }

        public async Task<PrepaidStatement?> GetStatementByIdAsync(int statementId)
        {
            return await _context.PrepaidStatements
                .AsNoTracking()
                .Include(s => s.Client)
                .FirstOrDefaultAsync(s => s.PrepaidStatementID == statementId);
        }

        public async Task<(DateTime? StartDate, DateTime EndDate, string Preset)> GetDefaultStatementRangeAsync(int clientId)
        {
            var lastStatement = await _context.PrepaidStatements
                .AsNoTracking()
                .Where(s => s.ClientID == clientId)
                .OrderByDescending(s => s.EndDate)
                .ThenByDescending(s => s.CreatedDate)
                .FirstOrDefaultAsync();

            if (lastStatement != null)
            {
                var start = lastStatement.EndDate.Date.AddDays(1);
                var end = DateTime.Today;
                if (start > end)
                {
                    start = end;
                }
                return (start, end, "since_last");
            }

            return (null, DateTime.Today, "since_last");
        }

        public async Task<byte[]> GenerateStatementPdfAsync(
            int clientId,
            DateTime? startDate,
            DateTime? endDate,
            string? notes,
            string userId)
        {
            var client = await _context.Clients
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ClientID == clientId);

            if (client == null)
            {
                throw new ArgumentException($"Client with ID {clientId} not found.");
            }

            var settings = await _context.Settings.AsNoTracking().FirstOrDefaultAsync();
            int timezoneOffset = await GetUserTimezoneOffsetMinutesAsync(userId);
            var ledger = await GetLedgerAsync(clientId, startDate, endDate, timezoneOffset);

            var periodText = startDate.HasValue
                ? $"{startDate.Value:MMM dd, yyyy} – {(endDate ?? DateTime.Today):MMM dd, yyyy}"
                : $"Through {(endDate ?? DateTime.Today):MMM dd, yyyy} (All Activity)";

            var rowsHtml = new StringBuilder();
            rowsHtml.Append($@"
                <tr class='opening-row'>
                    <td>{(startDate.HasValue ? startDate.Value.ToString("yyyy-MM-dd") : "-")}</td>
                    <td>Balance</td>
                    <td><b>Opening Balance</b></td>
                    <td class='num'>-</td>
                    <td class='num'><b>{ledger.OpeningBalance:F2}</b></td>
                </tr>");

            if (!ledger.Rows.Any())
            {
                rowsHtml.Append(@"
                    <tr>
                        <td colspan='5' style='text-align:center; color:#666; font-style:italic;'>No prepaid hours activity in this period.</td>
                    </tr>");
            }
            else
            {
                foreach (var row in ledger.Rows)
                {
                    var typeLabel = row.Type == "Pack" ? "Pack Added" : "Time Used";
                    var desc = string.IsNullOrWhiteSpace(row.ProjectName)
                        ? WebUtility.HtmlEncode(row.Description)
                        : $"<b>{WebUtility.HtmlEncode(row.ProjectName)}:</b> {WebUtility.HtmlEncode(row.Description)}";
                    var deltaStr = row.HoursDelta >= 0 ? $"+{row.HoursDelta:F2}" : $"{row.HoursDelta:F2}";
                    var deltaClass = row.HoursDelta >= 0 ? "num positive" : "num";
                    var balClass = row.RunningBalance < 0 ? "num negative" : "num";

                    rowsHtml.Append($@"
                        <tr>
                            <td style='white-space:nowrap;'>{row.Date:yyyy-MM-dd}</td>
                            <td style='white-space:nowrap;'>{typeLabel}</td>
                            <td>{desc}</td>
                            <td class='{deltaClass}'>{deltaStr}</td>
                            <td class='{balClass}'>{row.RunningBalance:F2}</td>
                        </tr>");
                }
            }

            var closingClass = ledger.ClosingBalance < 0 ? "num negative" : "num";
            rowsHtml.Append($@"
                <tr class='closing-row'>
                    <td colspan='3'><b>Closing Balance (Remaining Hours)</b></td>
                    <td class='num'><b>{(ledger.HoursAdded - ledger.HoursUsed >= 0 ? "+" : "")}{(ledger.HoursAdded - ledger.HoursUsed):F2}</b></td>
                    <td class='{closingClass}'><b>{ledger.ClosingBalance:F2}</b></td>
                </tr>");

            var notesSection = !string.IsNullOrWhiteSpace(notes)
                ? $"<div class='notes'><b>Notes:</b><br/>{WebUtility.HtmlEncode(notes).Replace("\n", "<br/>")}</div>"
                : "";

            var thankYouSection = !string.IsNullOrWhiteSpace(settings?.ThankYouMessage)
                ? $"<div class='footer'>{WebUtility.HtmlEncode(settings.ThankYouMessage).Replace("\n", "<br/>")}</div>"
                : "<div class='footer'>Thank you for your business!</div>";

            var addressHtml = WebUtility.HtmlEncode(settings?.AccountsReceivableAddress ?? "").Replace("\n", "<br/>");
            var recipientName = string.IsNullOrWhiteSpace(client.AccountsReceivableName)
                ? client.Name
                : $"{client.Name} ({client.AccountsReceivableName})";

            var html = $@"
<!DOCTYPE html>
<html>
<head>
<style>
    body {{ font-family: Helvetica, Arial, sans-serif; font-size: 11px; color: #333; margin: 20px; }}
    .header {{ overflow: auto; margin-bottom: 18px; }}
    .company-info {{ float: left; text-align: left; width: 55%; }}
    .statement-meta {{ float: right; text-align: right; width: 42%; }}
    .company-name {{ font-size: 16px; font-weight: bold; margin: 0 0 4px 0; }}
    .company-info p, .statement-meta p {{ margin: 2px 0; }}
    .title-bar {{ clear: both; text-align: center; margin: 14px 0 16px 0; padding: 10px; background-color: #f0f4f8; border: 1px solid #cbd5e1; }}
    .title-bar h1 {{ margin: 0; font-size: 18px; letter-spacing: 1px; color: #1e293b; }}
    .do-not-pay {{ display: inline-block; margin-top: 4px; padding: 2px 10px; background-color: #e2e8f0; color: #334155; font-size: 11px; font-weight: bold; letter-spacing: 1px; border-radius: 3px; }}
    .summary-table {{ width: 100%; border-collapse: collapse; margin-bottom: 18px; }}
    .summary-table td {{ border: 1px solid #cbd5e1; padding: 8px 10px; text-align: center; width: 25%; }}
    .summary-label {{ font-size: 10px; color: #64748b; text-transform: uppercase; display: block; margin-bottom: 3px; }}
    .summary-val {{ font-size: 15px; font-weight: bold; color: #0f172a; }}
    .ledger-table {{ width: 100%; border-collapse: collapse; margin-bottom: 18px; }}
    .ledger-table th, .ledger-table td {{ border: 1px solid #ddd; padding: 7px 8px; text-align: left; vertical-align: top; }}
    .ledger-table th {{ background-color: #f4f4f4; font-weight: bold; }}
    .num {{ text-align: right !important; white-space: nowrap; }}
    .positive {{ color: #15803d; font-weight: bold; }}
    .negative {{ color: #b91c1c; font-weight: bold; }}
    .opening-row {{ background-color: #f8fafc; }}
    .closing-row {{ background-color: #f1f5f9; font-size: 12px; }}
    .notes {{ margin-bottom: 16px; padding: 8px 10px; background-color: #fafafa; border: 1px solid #e5e7eb; }}
    .footer {{ margin-top: 20px; text-align: center; color: #64748b; font-size: 11px; }}
</style>
</head>
<body>
    <div class='header'>
        <div class='company-info'>
            <p class='company-name'>{WebUtility.HtmlEncode(settings?.CompanyName ?? "TaskTracker")}</p>
            {(string.IsNullOrWhiteSpace(addressHtml) ? "" : $"<p>{addressHtml}</p>")}
            {(string.IsNullOrWhiteSpace(settings?.AccountsReceivablePhone) ? "" : $"<p>{WebUtility.HtmlEncode(settings.AccountsReceivablePhone)}</p>")}
            {(string.IsNullOrWhiteSpace(settings?.AccountsReceivableEmail) ? "" : $"<p>{WebUtility.HtmlEncode(settings.AccountsReceivableEmail)}</p>")}
        </div>
        <div class='statement-meta'>
            <p><b>Client:</b> {WebUtility.HtmlEncode(recipientName)}</p>
            <p><b>Statement Date:</b> {DateTime.Today:MMM dd, yyyy}</p>
            <p><b>Period:</b> {WebUtility.HtmlEncode(periodText)}</p>
        </div>
    </div>

    <div class='title-bar'>
        <h1>PREPAID HOURS STATEMENT</h1>
        <div class='do-not-pay'>STATEMENT &mdash; DO NOT PAY</div>
    </div>

    <table class='summary-table'>
        <tr>
            <td>
                <span class='summary-label'>Opening Balance</span>
                <span class='summary-val'>{ledger.OpeningBalance:F2} hrs</span>
            </td>
            <td>
                <span class='summary-label'>Hours Added</span>
                <span class='summary-val'>+{ledger.HoursAdded:F2} hrs</span>
            </td>
            <td>
                <span class='summary-label'>Hours Used</span>
                <span class='summary-val'>-{ledger.HoursUsed:F2} hrs</span>
            </td>
            <td>
                <span class='summary-label'>Closing Balance</span>
                <span class='summary-val' style='{(ledger.ClosingBalance < 0 ? "color:#b91c1c;" : "color:#15803d;")}'>{ledger.ClosingBalance:F2} hrs</span>
            </td>
        </tr>
    </table>

    <table class='ledger-table'>
        <thead>
            <tr>
                <th style='width:12%;'>Date</th>
                <th style='width:13%;'>Type</th>
                <th style='width:51%;'>Description</th>
                <th class='num' style='width:11%;'>Hours</th>
                <th class='num' style='width:13%;'>Remaining</th>
            </tr>
        </thead>
        <tbody>
            {rowsHtml}
        </tbody>
    </table>

    {notesSection}
    {thankYouSection}
</body>
</html>";

            using var stream = new MemoryStream();
            var writer = new PdfWriter(stream);
            var pdf = new PdfDocument(writer);
            var document = new Document(pdf, PageSize.A4);
            HtmlConverter.ConvertToPdf(html, pdf, new ConverterProperties());
            document.Close();
            return stream.ToArray();
        }

        public async Task<(bool Success, string? ErrorMessage, PrepaidStatement? Statement, byte[]? PdfBytes, bool EmailSent)> CreateAndSendStatementAsync(
            int clientId,
            DateTime? startDate,
            DateTime? endDate,
            string? notes,
            string userId,
            bool sendEmail)
        {
            var client = await _context.Clients.FirstOrDefaultAsync(c => c.ClientID == clientId);
            if (client == null)
            {
                return (false, "Client not found.", null, null, false);
            }

            try
            {
                int timezoneOffset = await GetUserTimezoneOffsetMinutesAsync(userId);
                var effectiveEnd = (endDate ?? DateTime.Today).Date;
                var ledger = await GetLedgerAsync(clientId, startDate, effectiveEnd, timezoneOffset);

                var effectiveStart = startDate?.Date
                    ?? (ledger.Rows.Any() ? ledger.Rows.First().Date : effectiveEnd);

                var pdfBytes = await GenerateStatementPdfAsync(clientId, startDate, effectiveEnd, notes, userId);

                var statement = new PrepaidStatement
                {
                    ClientID = clientId,
                    StartDate = effectiveStart,
                    EndDate = effectiveEnd,
                    OpeningBalance = ledger.OpeningBalance,
                    HoursAdded = ledger.HoursAdded,
                    HoursUsed = ledger.HoursUsed,
                    ClosingBalance = ledger.ClosingBalance,
                    Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                    CreatedDate = DateTime.UtcNow
                };

                _context.PrepaidStatements.Add(statement);
                await _context.SaveChangesAsync();

                bool emailSent = false;
                string? warning = null;

                if (sendEmail)
                {
                    var settings = await _context.Settings.AsNoTracking().FirstOrDefaultAsync();
                    bool canSendEmail = !string.IsNullOrWhiteSpace(client.Email) &&
                                        !string.IsNullOrWhiteSpace(settings?.SmtpServer) &&
                                        settings?.SmtpPort.HasValue == true &&
                                        !string.IsNullOrWhiteSpace(settings?.SmtpSenderEmail);

                    if (canSendEmail)
                    {
                        try
                        {
                            var recipientName = string.IsNullOrWhiteSpace(client.AccountsReceivableName)
                                ? client.Name
                                : client.AccountsReceivableName;
                            var subject = $"Prepaid Hours Statement ({effectiveStart:MMM dd, yyyy} – {effectiveEnd:MMM dd, yyyy}) from {settings?.CompanyName}";
                            var body = $"<p>Dear {WebUtility.HtmlEncode(recipientName)},</p>" +
                                       $"<p>Please find your prepaid hours statement attached for the period {effectiveStart:MMM dd, yyyy} through {effectiveEnd:MMM dd, yyyy}.</p>" +
                                       $"<p><b>Remaining Prepaid Hours:</b> {ledger.ClosingBalance:F2} hrs</p>" +
                                       "<p>This is a statement for your records (no payment is due unless you would like to purchase another block of hours).</p>" +
                                       $"<p>Best regards,<br>{WebUtility.HtmlEncode(settings?.CompanyName ?? "")}</p>";

                            var fileName = $"PrepaidStatement_{client.Name.Replace(" ", "_")}_{effectiveEnd:yyyyMMdd}.pdf";
                            await _emailService.SendEmailAsync(client.Email, subject, body, client, pdfBytes, fileName);

                            statement.SentDate = DateTime.UtcNow;
                            await _context.SaveChangesAsync();
                            emailSent = true;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to email prepaid statement {StatementId} to client {ClientId}. Falling back to download.", statement.PrepaidStatementID, clientId);
                            warning = "Statement was saved, but sending the email failed. The PDF will be downloaded instead.";
                        }
                    }
                    else
                    {
                        warning = string.IsNullOrWhiteSpace(client.Email)
                            ? "Statement was saved, but the client has no email address. The PDF will be downloaded instead."
                            : "Statement was saved, but SMTP settings are incomplete. The PDF will be downloaded instead.";
                    }
                }

                return (true, warning, statement, pdfBytes, emailSent);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating/sending prepaid statement for client {ClientId}", clientId);
                return (false, "An error occurred while generating the prepaid statement.", null, null, false);
            }
        }

        public async Task<(bool Success, string? ErrorMessage)> EnablePrepaidForClientAsync(int clientId, decimal? defaultPackHours)
        {
            var client = await _context.Clients.FindAsync(clientId);
            if (client == null)
            {
                return (false, "Client not found.");
            }

            client.TrackPrepaidHours = true;
            if (defaultPackHours.HasValue && defaultPackHours.Value > 0m)
            {
                client.DefaultPrepaidPackHours = defaultPackHours.Value;
            }
            else if (!client.DefaultPrepaidPackHours.HasValue)
            {
                client.DefaultPrepaidPackHours = 7m;
            }

            await _context.SaveChangesAsync();
            return (true, null);
        }

        private async Task<int> GetUserTimezoneOffsetMinutesAsync(string userId)
        {
            if (string.IsNullOrEmpty(userId))
            {
                return 0;
            }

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
