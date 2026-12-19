using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TaskTracker.Services
{
    public class RecurringExpenseHostedService : BackgroundService
    {
        private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<RecurringExpenseHostedService> _logger;

        public RecurringExpenseHostedService(
            IServiceScopeFactory scopeFactory,
            ILogger<RecurringExpenseHostedService> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(StartupDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunCheckSafeAsync(stoppingToken);

            using var timer = new PeriodicTimer(CheckInterval);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    await RunCheckSafeAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Graceful shutdown
            }
        }

        private async Task RunCheckSafeAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var recurringService = scope.ServiceProvider.GetRequiredService<IRecurringExpenseService>();
                int created = await recurringService.GenerateDueExpensesAsync(cancellationToken: stoppingToken);
                _logger.LogInformation("Recurring expense background check completed: {Created} unbilled expense(s) created.", created);
            }
            catch (OperationCanceledException)
            {
                // Shutdown requested
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during recurring expense background check.");
            }
        }
    }
}
