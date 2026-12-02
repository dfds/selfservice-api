using SelfService.Application;

namespace SelfService.Infrastructure.BackgroundJobs;

/// <summary>
/// Completes 1Password recoveries the portal started once the user has set their new password,
/// confirms begins whose answer was lost, and closes or fails the rest. Registered only when SS_OPMGMT_ENDPOINT is set.
/// </summary>
public class CompletePendingOnePasswordRecoveries : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    private readonly IServiceProvider _serviceProvider;

    public CompletePendingOnePasswordRecoveries(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Task.Run(
            async () =>
            {
                try
                {
                    while (!stoppingToken.IsCancellationRequested)
                    {
                        await DoWork(stoppingToken);
                        await Task.Delay(Interval, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            },
            stoppingToken
        );
    }

    private async Task DoWork(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<CompletePendingOnePasswordRecoveries>>();

        using var _ = logger.BeginScope(
            "{BackgroundJob} {CorrelationId}",
            nameof(CompletePendingOnePasswordRecoveries),
            Guid.NewGuid()
        );
        var service = scope.ServiceProvider.GetRequiredService<IOnePasswordRecoveryApplicationService>();

        try
        {
            await service.CompletePending(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception e)
        {
            logger.LogError(e, "Error completing pending 1Password recoveries");
        }
    }
}
