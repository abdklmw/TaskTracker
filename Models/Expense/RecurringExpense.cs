using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TaskTracker.Models.Expense
{
    public class RecurringExpense
    {
        public int RecurringExpenseID { get; set; }

        [Required]
        public int ClientID { get; set; }
        public virtual Client.Client? Client { get; set; }

        [Required]
        public int ProductID { get; set; }
        public virtual Product.Product? Product { get; set; }

        [Required]
        [StringLength(500)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        [DisplayName("Unit Amount")]
        public decimal UnitAmount { get; set; }

        [Required]
        [Range(0.01, 999999.99, ErrorMessage = "Quantity must be greater than 0.")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Quantity { get; set; } = 1m;

        [Required]
        [StringLength(20)]
        public string Frequency { get; set; } = "Yearly"; // Monthly, Quarterly, Yearly

        [Range(1, 120, ErrorMessage = "Interval must be at least 1.")]
        [DisplayName("Every")]
        public int IntervalCount { get; set; } = 1;

        [Required]
        [Column(TypeName = "date")]
        [DisplayName("Next Due Date")]
        public DateTime NextDueDate { get; set; } = DateTime.Today;

        [Column(TypeName = "date")]
        [DisplayName("End Date")]
        public DateTime? EndDate { get; set; }

        [DisplayName("Active")]
        public bool IsActive { get; set; } = true;

        [Column(TypeName = "date")]
        [DisplayName("Last Generated")]
        public DateTime? LastGeneratedDate { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        [NotMapped]
        public decimal TotalAmount => UnitAmount * Quantity;

        [NotMapped]
        public string FrequencyDisplay
        {
            get
            {
                if (IntervalCount <= 1)
                {
                    return Frequency;
                }

                string unit = Frequency switch
                {
                    "Monthly" => "Months",
                    "Quarterly" => "Quarters",
                    _ => "Years"
                };
                return $"Every {IntervalCount} {unit}";
            }
        }
    }
}
