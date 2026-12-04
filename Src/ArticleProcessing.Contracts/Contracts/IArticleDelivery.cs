using ArticleProcessing.Models;

namespace ArticleProcessing.Contracts.Contracts;

public interface IArticleDelivery : IAsyncDisposable
{
    Article Article { get; }
    Task AcknowledgeAsync(CancellationToken cancellationToken = default);
    Task DeadLetterAsync(CancellationToken cancellationToken = default);
}
