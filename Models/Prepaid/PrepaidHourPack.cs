using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TaskTracker.Models.Prepaid
{
    public class PrepaidHourPack
    {
        public int PrepaidHourPackID { get; set; }

        [Required]
        public int ClientID { get; set; }
        public virtual Client.Client? Client { get; set; }

        [Required]
        [Column(TypeName = "date")]
        [DisplayName("Purchase Date")]
        public DateTime PurchaseDate { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Hours Purchased")]
        public decimal HoursPurchased { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        [Range(0, 100000, ErrorMessage = "Rate must be 0 or greater.")]
        public decimal Rate { get; set; }

        [Required]
        [StringLength(500)]
        public string Description { get; set; } = string.Empty;

        public int? InvoiceID { get; set; }
        public virtual Invoice.Invoice? Invoice { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [NotMapped]
        public decimal TotalAmount => HoursPurchased * Rate;
    }
}
