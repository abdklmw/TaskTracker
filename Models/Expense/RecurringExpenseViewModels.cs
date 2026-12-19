using System.Collections.Generic;

namespace TaskTracker.Models.Expense
{
    public class RecurringExpensesIndexViewModel
    {
        public List<RecurringExpense> Schedules { get; set; } = new List<RecurringExpense>();
        public int SelectedClientID { get; set; }
        public string? ClientName { get; set; }
        public int ActiveCount { get; set; }
        public int PausedCount { get; set; }
        public int DueCount { get; set; }
        public RecurringExpense NewSchedule { get; set; } = new RecurringExpense();
    }
}
