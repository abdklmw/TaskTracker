using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.EntityFrameworkCore;
using Serilog; // Add Serilog
using TaskTracker.Data;
using TaskTracker.Services;

var builder = WebApplication.CreateBuilder(args);

// Configure Serilog
builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration) // Read from appsettings.json
        .ReadFrom.Services(services)
        .Enrich.FromLogContext();
    // Log the environment for debugging
    configuration.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} ({Environment}){NewLine}{Exception}");
});

// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();
builder.Services.AddDefaultIdentity<ApplicationUser>(options => options.SignIn.RequireConfirmedAccount = true)
    .AddEntityFrameworkStores<AppDbContext>();
builder.Services.AddControllersWithViews(options =>
{
    // Add global authorization filter with exclusions
    options.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build()));
    // Add global client selector filter (supports DI)
    options.Filters.Add<TaskTracker.Filters.GlobalClientFilter>();
});

// Configure authentication to ensure login path and allow anonymous access to Identity pages
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Identity/Account/Login";
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromDays(365);
    options.SlidingExpiration = true;
});

// Allow anonymous access to Identity pages
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AllowAnonymousIdentity", policy =>
        policy.Requirements.Add(new AllowAnonymousRequirement()));
});
builder.Services.AddSingleton<IAuthorizationHandler, AllowAnonymousHandler>();

// Register SetupService
builder.Services.AddScoped<SetupService>();

// Register SettingsService
builder.Services.AddScoped<ISettingsService, SettingsService>();

// Register ClientService
builder.Services.AddScoped<ClientService>();

// Register ProjectService
builder.Services.AddScoped<ProjectService>();

// Register ExpenseService
builder.Services.AddScoped<ExpenseService>();

// Register ProductService
builder.Services.AddScoped<ProductService>();

// Register InvoiceService
builder.Services.AddScoped<IInvoiceService, InvoiceService>();

// Register PrepaidHoursService
builder.Services.AddScoped<IPrepaidHoursService, PrepaidHoursService>();

// Register RecurringExpenseService and background scheduler
builder.Services.AddScoped<IRecurringExpenseService, RecurringExpenseService>();
builder.Services.AddHostedService<RecurringExpenseHostedService>();

// Register TimeEntryService
builder.Services.AddScoped<TimeEntryService>();

// Register EmailService
builder.Services.AddScoped<IEmailService, EmailService>();

// Register UserService
builder.Services.AddScoped<IUserService, UserService>();

// Register UserPreferenceService
builder.Services.AddScoped<IUserPreferenceService, UserPreferenceService>();

// Add Data Protection Configuration — persist keys to the database so they survive
// IIS app pool recycles without needing file system write access
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<AppDbContext>()
    .SetApplicationName("TaskTracker");

// Register GlobalClientFilter for DI
builder.Services.AddScoped<TaskTracker.Filters.GlobalClientFilter>();

var app = builder.Build();

// Apply pending migrations at startup
using (var scope = app.Services.CreateScope())
{
    try
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        app.Logger.LogInformation("Applying pending migrations...");
        dbContext.Database.Migrate();
        app.Logger.LogInformation("Migrations completed successfully");
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "An error occurred while migrating the database");
        throw;
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

//app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Replace the app.UseEndpoints block with top-level route registrations
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapRazorPages()
    .WithMetadata(new AllowAnonymousAttribute()); // Allow anonymous access to all Razor Pages (Identity)

// Log application startup
app.Logger.LogInformation("Application started in {Environment} environment", app.Environment.EnvironmentName);

app.Run();

// Custom authorization handler to allow anonymous access to specific routes
public class AllowAnonymousRequirement : IAuthorizationRequirement { }
public class AllowAnonymousHandler : AuthorizationHandler<AllowAnonymousRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowAnonymousRequirement requirement)
    {
        context.Succeed(requirement);
        return Task.CompletedTask;
    }
}