namespace TripleBackend.Services;

/// <summary>
/// Keeps error reports to the 90 days the privacy policy promises.
///
/// A timer rather than pruning on each new report, which is how direct messages are kept to
/// their thirty days: messages arrive all the time, but error reports should hardly ever, and a
/// quiet month would leave reports past their date. Once at startup and then every six hours, so
/// nothing outlives the promise by more than a few hours, and a restart does not wait a whole
/// interval.
///
/// Play time (UsageDay) is kept to its year by the same sweep: the same kind of row, from the
/// same anonymous kind of endpoint, and one timer is enough for both.
/// </summary>
public sealed class ErrorReportSweepService(
    IServiceScopeFactory scopes,
    ILogger<ErrorReportSweepService> logger) : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval);

        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IErrorReportService>().PruneAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<IUsageService>().PruneAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // One failed sweep must not stop every later one.
                logger.LogError(ex, "Error report sweep failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
