namespace Ofertas.Worker.Jobs;

/// <summary>
/// Job periódico simples: roda, espera o intervalo, roda de novo. Falha de uma execução não mata o job.
/// Um scheduler (Quartz/Hangfire) só se justificaria com cron complexo ou vários Workers.
/// </summary>
public abstract class PeriodicJob(IServiceScopeFactory scopes, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }
    protected virtual TimeSpan InitialDelay => TimeSpan.FromSeconds(5);
    protected abstract Task RunAsync(IServiceProvider sp, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(InitialDelay, ct);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await RunAsync(scope.ServiceProvider, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Job {Job} falhou", GetType().Name); }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
