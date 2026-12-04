using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence;

namespace ArticleProcessing.Worker;

public class ArticleWorker(IArticleQueue articleQueue, IServiceScopeFactory scopeFactory,
    ILogger<ArticleWorker> logger, IConfiguration configuration) : BackgroundService, IArticleWorker
{
    private readonly TimeSpan _processingTimeout = GetDuration(configuration, "ArticleWorker:ProcessingTimeoutSeconds");
    private readonly TimeSpan _queueRetryDelay = GetDuration(configuration, "ArticleWorker:QueueRetryDelaySeconds");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var delivery = await articleQueue.DequeueAsync(stoppingToken);
                try
                {
                    await ProcessAsync(delivery.Article, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    delivery.Article.Status = ArticleStatus.Failed;
                    logger.LogError(ex, "Could not save article {ArticleId}. Sending it to the failure queue.", delivery.Article.Id);
                    await delivery.DeadLetterAsync(stoppingToken);
                    continue;
                }

                await delivery.AcknowledgeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Article queue operation failed. Retrying shortly.");
                await Task.Delay(_queueRetryDelay, stoppingToken);
            }
        }
    }
    public async Task ProcessAsync(Article article, CancellationToken cancellationToken)
    {
        using var processingCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        processingCancellation.CancelAfter(_processingTimeout);

        await using var scope = scopeFactory.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<ArticleWriter>();
        var publishedArticle = new Article
        {
            Id = article.Id,
            OwnerId = article.OwnerId,
            Title = article.Title,
            Body = article.Body,
            CreatedOn = article.CreatedOn,
            ProcessedOn = DateTime.UtcNow,
            Status = ArticleStatus.Published
        };

        try
        {
            await writer.SaveAsync(publishedArticle, processingCancellation.Token);
        }
        catch (OperationCanceledException ex) when (processingCancellation.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Article {article.Id} exceeded the {_processingTimeout.TotalSeconds}-second processing timeout.", ex);
        }
    }
    private static TimeSpan GetDuration(IConfiguration configuration, string key)
    {
        const int maxTimeoutSeconds = (int)((uint.MaxValue - 1) / 1000);
        var seconds = configuration.GetRequiredSection(key).Get<int>();
        if (seconds is < 1 or > maxTimeoutSeconds)
        {
            throw new InvalidOperationException($"{key} must be between 1 and {maxTimeoutSeconds} seconds.");
        }

        return TimeSpan.FromSeconds(seconds);
    }
}
