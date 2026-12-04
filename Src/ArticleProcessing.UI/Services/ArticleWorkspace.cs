using System.Net;

namespace ArticleProcessing.UI.Services;

public sealed record SaveNotification(Guid ArticleId, string Title, DateTimeOffset SavedAt);

public sealed class ArticleWorkspace(ArticleApiSession session, ILogger<ArticleWorkspace> logger,
    SaveTrackingSettings settings) : IDisposable
{
    private readonly HashSet<Guid> pending = [];
    private readonly List<SaveNotification> notifications = [];
    private readonly CancellationTokenSource lifetime = new();

    public event Action? Changed;

    public IReadOnlyList<SaveNotification> Notifications => notifications;
    public int UnreadCount => notifications.Count;

    public void TrackSubmission(Guid id, string title)
    {
        if (!pending.Add(id))
        {
            return;
        }

        _ = VerifySaveAsync(id, title, lifetime.Token);
    }

    public void MarkRead(Guid articleId)
    {
        if (notifications.RemoveAll(notification => notification.ArticleId == articleId) > 0)
        {
            Changed?.Invoke();
        }
    }

    private async Task VerifySaveAsync(Guid id, string title, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.Timeout);
        using var timer = new PeriodicTimer(settings.PollInterval);

        try
        {
            using var client = await session.CreateClientAsync();
            do
            {
                using var response = await client.GetAsync($"/articles/{id:D}/save-status", timeout.Token);
                if (response.StatusCode == HttpStatusCode.NoContent)
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        notifications.Insert(0, new SaveNotification(id, title, DateTimeOffset.UtcNow));
                        Changed?.Invoke();
                    }
                    break;
                }

                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    break;
                }
            }
            while (await timer.WaitForNextTickAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Could not verify the save for article {ArticleId}.", id);
        }
        finally
        {
            pending.Remove(id);
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }

}