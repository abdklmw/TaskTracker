using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace TaskTracker.Models.Prepaid
{
    public class PrepaidClientSummaryViewModel
    {
        public int ClientID { get; set; }
        public string ClientName { get; set; } = string.Empty;
        public decimal DefaultRate { get; set; }
        public decimal? DefaultPrepaidPackHours { get; set; }
        public decimal TotalPurchased { get; set; }
        public decimal TotalUsed { get; set; }
        public decimal RemainingHours { get; set; }
        public int UnpaidPackInvoiceCount { get; set; }
        public DateTime? LastStatementDate { get; set; }
        public DateTime? LastStatementEndDate { get; set; }
    }

    public class PrepaidLedgerRowViewModel
    {
        public DateTime Date { get; set; }
        public string Type { get; set; } = string.Empty; // "Pack" or "Time"
        public string? ProjectName { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal HoursDelta { get; set; }
        public decimal RunningBalance { get; set; }
        public int? PackID { get; set; }
        public int? TimeEntryID { get; set; }
        public int? InvoiceID { get; set; }
    }

    public class PrepaidLedgerResult
    {
        public int ClientID { get; set; }
        public string ClientName { get; set; } = string.Empty;
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public decimal OpeningBalance { get; set; }
        public decimal HoursAdded { get; set; }
        public decimal HoursUsed { get; set; }
        public decimal ClosingBalance { get; set; }
        public List<PrepaidLedgerRowViewModel> Rows { get; set; } = new List<PrepaidLedgerRowViewModel>();
    }

    public class PrepaidPackFormModel
    {
        public int? PrepaidHourPackID { get; set; }

        [Required]
        public int ClientID { get; set; }

        [Required]
        public DateTime PurchaseDate { get; set; } = DateTime.Today;

        [Required]
        public decimal HoursPurchased { get; set; } = 7m;

        [Required]
        [Range(0, 100000, ErrorMessage = "Rate must be 0 or greater.")]
        public decimal Rate { get; set; }

        [Required]
        [StringLength(500)]
        public string Description { get; set; } = string.Empty;

        [StringLength(1000)]
        public string? Notes { get; set; }

        public bool CreateInvoice { get; set; } = true;

        public bool IsOpeningBalance { get; set; } = false;
    }

    public class PrepaidIndexViewModel
    {
        public bool IsAllClientsMode { get; set; }
        public List<PrepaidClientSummaryViewModel> ClientSummaries { get; set; } = new List<PrepaidClientSummaryViewModel>();
        public Client.Client? SelectedClient { get; set; }
        public bool ClientTracksPrepaid { get; set; }
        public PrepaidClientSummaryViewModel? Summary { get; set; }
        public PrepaidLedgerResult? Ledger { get; set; }
        public string ActivePreset { get; set; } = "since_last";
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public List<PrepaidHourPack> Packs { get; set; } = new List<PrepaidHourPack>();
        public List<PrepaidStatement> Statements { get; set; } = new List<PrepaidStatement>();
        public PrepaidPackFormModel NewPack { get; set; } = new PrepaidPackFormModel();
    }
}
