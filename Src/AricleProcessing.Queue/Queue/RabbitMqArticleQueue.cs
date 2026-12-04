using System.Text.Json;
using System.Text.Json.Serialization;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using RabbitMQ.Client;

namespace AricleProcessing.Queue.Queue;

public sealed partial class RabbitMqArticleQueue : IArticleQueue, IAsyncDisposable
{
    private readonly TimeSpan _emptyQueueDelay;
    private readonly string _queueName;
    private readonly string _failedQueueName;
    private readonly ConnectionFactory _factory;
    private readonly SemaphoreSlim _connectionLock = new(1);
    private IConnection? _connection;

    public RabbitMqArticleQueue(string connectionString, string queueName, string failedQueueName, int emptyQueueDelayMilliseconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        ArgumentException.ThrowIfNullOrWhiteSpace(failedQueueName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(emptyQueueDelayMilliseconds);
        if (string.Equals(queueName, failedQueueName, StringComparison.Ordinal))
        {
            throw new ArgumentException("The main and failed queue names must be different.", nameof(failedQueueName));
        }

        _queueName = queueName;
        _failedQueueName = failedQueueName;
        _emptyQueueDelay = TimeSpan.FromMilliseconds(emptyQueueDelayMilliseconds);
        _factory = new() { Uri = new Uri(connectionString), AutomaticRecoveryEnabled = false };
    }

    public async Task EnqueueAsync(Article article, CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken);
        var options = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, cancellationToken);
        await PublishAsync(channel, _queueName, article, cancellationToken);
    }

    public async Task<IArticleDelivery> DequeueAsync(CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken);
        var options = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        var channel = await connection.CreateChannelAsync(options, cancellationToken);
        try
        {
            while (true)
            {
                var message = await channel.BasicGetAsync(_queueName, autoAck: false, cancellationToken);
                if (message is null)
                {
                    await Task.Delay(_emptyQueueDelay, cancellationToken);
                    continue;
                }

                Article? article;
                try
                {
                    article = JsonSerializer.Deserialize(message.Body.Span, QueueJsonContext.Default.Article);
                }
                catch (JsonException)
                {
                    await channel.BasicRejectAsync(message.DeliveryTag, requeue: false, cancellationToken);
                    continue;
                }

                if (article is null)
                {
                    await channel.BasicRejectAsync(message.DeliveryTag, requeue: false, cancellationToken);
                    continue;
                }

                return new Delivery(article, channel, message.DeliveryTag, _failedQueueName);
            }
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    private static async Task PublishAsync(IChannel channel, string queueName, Article article, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(article, QueueJsonContext.Default.Article);
        var properties = new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = article.Id.ToString() };
        await channel.BasicPublishAsync("", queueName, mandatory: true, properties, body, cancellationToken);
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            var connection = await _factory.CreateConnectionAsync(cancellationToken);
            try
            {
                await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
                await channel.QueueDeclareAsync(_failedQueueName, durable: true, exclusive: false, autoDelete: false,
                    arguments: null, cancellationToken: cancellationToken);
                await channel.QueueDeclareAsync(_queueName, durable: true, exclusive: false, autoDelete: false,
                    arguments: new Dictionary<string, object?>
                    {
                        ["x-dead-letter-exchange"] = "",
                        ["x-dead-letter-routing-key"] = _failedQueueName
                    }, cancellationToken: cancellationToken);
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }

            _connection = connection;
            return connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _connectionLock.Dispose();
    }
}

[JsonSerializable(typeof(Article))]
internal partial class QueueJsonContext : JsonSerializerContext
{
}
