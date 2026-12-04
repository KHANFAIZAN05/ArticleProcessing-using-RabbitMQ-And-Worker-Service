using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using RabbitMQ.Client;

namespace AricleProcessing.Queue.Queue;

public sealed partial class RabbitMqArticleQueue
{
    private sealed class Delivery(Article article, IChannel channel, ulong tag, string failedQueueName) : IArticleDelivery
    {
        public Article Article { get; } = article;

        public async Task AcknowledgeAsync(CancellationToken cancellationToken = default)
            => await channel.BasicAckAsync(tag, multiple: false, cancellationToken);

        public async Task DeadLetterAsync(CancellationToken cancellationToken = default)
        {
            await PublishAsync(channel, failedQueueName, Article, cancellationToken);
            await AcknowledgeAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => channel.DisposeAsync();
    }
}
