using ArticleProcessing.Models;

namespace ArticleProcessing.Contracts.Contracts;

public interface IArticleQueue
{
    Task EnqueueAsync(Article article, CancellationToken cancellationToken = default);
    Task<IArticleDelivery> DequeueAsync(CancellationToken cancellationToken = default);
}
