using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ArticleProcessing.Worker.UnitTests;

public class ArticleWorkerTests
{
    [Fact]
    public async Task ProcessingFailureDeadLettersWithoutAcknowledging()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var delivery = new RecordingDelivery();
        using var worker = CreateWorker(services, delivery, "60");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await worker.StartAsync(timeout.Token);
        try
        {
            Assert.Equal(ArticleStatus.Failed, await delivery.FailedStatus.Task.WaitAsync(timeout.Token));
            Assert.False(delivery.Acknowledged);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void RejectsNonpositiveProcessingTimeout(string timeout)
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() => CreateWorker(services, new RecordingDelivery(), timeout));
    }

    private static ArticleWorker CreateWorker(IServiceProvider services, RecordingDelivery delivery, string timeout) =>
        new(new SingleDeliveryQueue(delivery), services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ArticleWorker>.Instance, new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ArticleWorker:ProcessingTimeoutSeconds"] = timeout,
                    ["ArticleWorker:QueueRetryDelaySeconds"] = "2"
                })
                .Build());

    private sealed class SingleDeliveryQueue(RecordingDelivery delivery) : IArticleQueue
    {
        private bool _delivered;

        public Task EnqueueAsync(Article article, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<IArticleDelivery> DequeueAsync(CancellationToken cancellationToken = default)
        {
            if (_delivered)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            _delivered = true;
            return delivery;
        }
    }

    private sealed class RecordingDelivery : IArticleDelivery
    {
        public Article Article { get; } = new() { Id = Guid.NewGuid(), Status = ArticleStatus.Pending };
        public TaskCompletionSource<ArticleStatus> FailedStatus { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Acknowledged { get; private set; }

        public Task AcknowledgeAsync(CancellationToken cancellationToken = default)
        {
            Acknowledged = true;
            return Task.CompletedTask;
        }

        public Task DeadLetterAsync(CancellationToken cancellationToken = default)
        {
            FailedStatus.SetResult(Article.Status);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
