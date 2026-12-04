using ArticleProcessing.API.Services;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using Xunit;

namespace ArticleProcessing.API.UnitTests;

public class ArticleQueueServiceTests
{
    [Fact]
    public async Task ProcessingForwardsArticleAndCancellationTokenToQueue()
    {
        var queue = new RecordingQueue();
        var service = new ArticleQueueService(queue);
        var article = new Article { Id = Guid.NewGuid(), Title = "Title", Body = "Body" };
        using var cancellation = new CancellationTokenSource();

        await service.ProcessArticleAsync(article, cancellation.Token);

        Assert.Same(article, queue.Article);
        Assert.Equal(cancellation.Token, queue.Token);
    }

    private sealed class RecordingQueue : IArticleQueue
    {
        public Article? Article { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task EnqueueAsync(Article article, CancellationToken cancellationToken = default)
        {
            Article = article;
            Token = cancellationToken;
            return Task.CompletedTask;
        }

        public Task<IArticleDelivery> DequeueAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
