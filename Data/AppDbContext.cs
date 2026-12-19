using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskTracker.Models;
using TaskTracker.Models.Client;
using TaskTracker.Models.Expense;
using TaskTracker.Models.Invoice;
using TaskTracker.Models.Prepaid;
using TaskTracker.Models.Product;
using TaskTracker.Models.Project;
using TaskTracker.Models.TimeEntries;

namespace TaskTracker.Data
{
    public class AppDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options)
            : base(options)
        {
        }

        public DbSet<Client> Clients { get; set; }
        public DbSet<Expense> Expenses { get; set; }
        public DbSet<Project> Projects { get; set; }
        public DbSet<TimeEntry> TimeEntries { get; set; }
        public DbSet<Invoice> Invoices { get; set; }
        public DbSet<InvoiceTimeEntry> InvoiceTimeEntries { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<InvoiceExpense> InvoiceExpenses { get; set; }
        public DbSet<Settings> Settings { get; set; }
        public DbSet<DataProtectionKey> DataProtectionKeys { get; set; }
        public DbSet<PrepaidHourPack> PrepaidHourPacks { get; set; }
        public DbSet<PrepaidStatement> PrepaidStatements { get; set; }
        public DbSet<RecurringExpense> RecurringExpenses { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // TimeEntry relationships
            modelBuilder.Entity<TimeEntry>()
                .HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<TimeEntry>()
                .HasOne(t => t.Client)
                .WithMany()
                .HasForeignKey(t => t.ClientID)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<TimeEntry>()
                .HasOne(t => t.Project)
                .WithMany(p => p.TimeEntries)
                .HasForeignKey(t => t.ProjectID)
                .OnDelete(DeleteBehavior.Cascade);

            // Configure InvoiceTimeEntry composite key
            modelBuilder.Entity<InvoiceTimeEntry>()
                .HasKey(ite => new { ite.InvoiceID, ite.TimeEntryID });

            // Configure InvoiceExpense primary key (surrogate)
            modelBuilder.Entity<InvoiceExpense>()
                .HasKey(ie => ie.InvoiceExpenseID);

            // Allow same product at different costs, but prevent duplicate product+cost on same invoice
            modelBuilder.Entity<InvoiceExpense>()
                .HasIndex(ie => new { ie.InvoiceID, ie.ProductID, ie.UnitAmount })
                .IsUnique();

            // Invoice relationships
            modelBuilder.Entity<Invoice>()
                .HasOne(i => i.Client)
                .WithMany()
                .HasForeignKey(i => i.ClientID)
                .OnDelete(DeleteBehavior.Cascade);

            // InvoiceTimeEntry relationships
            modelBuilder.Entity<InvoiceTimeEntry>()
                .HasOne(ite => ite.Invoice)
                .WithMany(i => i.InvoiceTimeEntries)
                .HasForeignKey(ite => ite.InvoiceID)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<InvoiceTimeEntry>()
                .HasOne(ite => ite.TimeEntry)
                .WithMany()
                .HasForeignKey(ite => ite.TimeEntryID)
                .OnDelete(DeleteBehavior.NoAction);

            // InvoiceExpenses relationships
            modelBuilder.Entity<InvoiceExpense>()
                .HasOne(ip => ip.Invoice)
                .WithMany(i => i.InvoiceExpenses)
                .HasForeignKey(ip => ip.InvoiceID)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<InvoiceExpense>()
                .HasOne(ip => ip.Product)
                .WithMany(p => p.InvoiceProducts)
                .HasForeignKey(ip => ip.ProductID)
                .OnDelete(DeleteBehavior.NoAction);

            // PrepaidHourPack relationships
            // Use NoAction on Invoice FK to avoid SQL Server multiple cascade paths (Client -> Invoice -> PrepaidHourPack vs Client -> PrepaidHourPack)
            modelBuilder.Entity<PrepaidHourPack>()
                .HasOne(p => p.Client)
                .WithMany()
                .HasForeignKey(p => p.ClientID)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PrepaidHourPack>()
                .HasOne(p => p.Invoice)
                .WithMany()
                .HasForeignKey(p => p.InvoiceID)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<PrepaidHourPack>()
                .HasIndex(p => new { p.ClientID, p.PurchaseDate });

            // PrepaidStatement relationships
            modelBuilder.Entity<PrepaidStatement>()
                .HasOne(s => s.Client)
                .WithMany()
                .HasForeignKey(s => s.ClientID)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PrepaidStatement>()
                .HasIndex(s => new { s.ClientID, s.EndDate });

            // RecurringExpense relationships
            // Use NoAction on Product and Expense -> RecurringExpense FKs to avoid SQL Server multiple cascade paths
            modelBuilder.Entity<RecurringExpense>()
                .HasOne(r => r.Client)
                .WithMany()
                .HasForeignKey(r => r.ClientID)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<RecurringExpense>()
                .HasOne(r => r.Product)
                .WithMany()
                .HasForeignKey(r => r.ProductID)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<RecurringExpense>()
                .HasIndex(r => new { r.IsActive, r.NextDueDate });

            modelBuilder.Entity<RecurringExpense>()
                .HasIndex(r => new { r.ClientID, r.IsActive });

            modelBuilder.Entity<Expense>()
                .HasOne(e => e.RecurringExpense)
                .WithMany()
                .HasForeignKey(e => e.RecurringExpenseID)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<Expense>()
                .HasIndex(e => new { e.RecurringExpenseID, e.ExpenseDate });

            // Configure Settings entity
            // Seed a default Settings record
            modelBuilder.Entity<Settings>().HasData(
                new Settings
                {
                    Id = 1,
                    CompanyName = "Default Company",
                    AccountsReceivableAddress = null,
                    AccountsReceivablePhone = null,
                    AccountsReceivableEmail = null,
                    PaymentInformation = null,
                    ThankYouMessage = null,
                    DefaultHourlyRate = 0m,
                    SmtpServer = null,
                    SmtpPort = null,
                    SmtpSenderEmail = null,
                    SmtpUsername = null,
                    SmtpPassword = null,
                    SingletonGuard = 0
                }
            );

            // Enforce single record with a unique index
            modelBuilder.Entity<Settings>()
                .Property<int>("SingletonGuard")
                .HasDefaultValue(0)
                .ValueGeneratedNever();
            modelBuilder.Entity<Settings>()
                .HasIndex("SingletonGuard")
                .IsUnique();

            // Configure unique index for ProductSku
            modelBuilder.Entity<Product>()
                .HasIndex(p => p.ProductSku)
                .IsUnique();
        }
    }
}
