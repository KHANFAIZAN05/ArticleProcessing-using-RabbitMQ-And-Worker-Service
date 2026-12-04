using ArticleProcessing.Persistence;

namespace ArticleProcessing.Worker;

internal sealed class ArticleArchiveWorker(IServiceScopeFactory scopeFactory, ArchiveSettings settings,
    ILogger<ArticleArchiveWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.PollInterval);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<ArticleArchiveProcessor>();
                foreach (var id in await processor.FindReadyRequestsAsync(settings.BatchSize, stoppingToken))
                {
                    try
                    {
                        await processor.ResolveAsync(id, stoppingToken);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogError(ex, "Could not resolve article delete request {RequestId}", id);
                        // A failed operation can leave tracked changes in this scope.
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not poll article delete requests");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

internal sealed record ArchiveSettings(TimeSpan PollInterval, int BatchSize);