using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TaskTracker.Models.Prepaid
{
    public class PrepaidStatement
    {
        public int PrepaidStatementID { get; set; }

        [Required]
        public int ClientID { get; set; }
        public virtual Client.Client? Client { get; set; }

        [Required]
        [Column(TypeName = "date")]
        [DisplayName("Start Date")]
        public DateTime StartDate { get; set; }

        [Required]
        [Column(TypeName = "date")]
        [DisplayName("End Date")]
        public DateTime EndDate { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Opening Balance")]
        public decimal OpeningBalance { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Hours Added")]
        public decimal HoursAdded { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Hours Used")]
        public decimal HoursUsed { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Closing Balance")]
        public decimal ClosingBalance { get; set; }

        [DisplayName("Sent Date")]
        public DateTime? SentDate { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [StringLength(1000)]
        public string? Notes { get; set; }
    }
}
