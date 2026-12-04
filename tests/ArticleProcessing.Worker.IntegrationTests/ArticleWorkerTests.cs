using AricleProcessing.Queue.Queue;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence;
using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;
using Xunit;
using static ArticleProcessing.Persistence.ArticleWriter;

namespace ArticleProcessing.Worker.IntegrationTests;

public class ArticleWorkerTests
{
    [Fact]
    public async Task WorkerConsumesQueuedArticleAndSavesItAsPublished()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        await using var broker = new RabbitMqBuilder().WithImage("rabbitmq:4.1-alpine").Build();
        await using var sql = new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await Task.WhenAll(broker.StartAsync(token), sql.StartAsync(token));

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["ArticleWorker:ProcessingTimeoutSeconds"] = "60";
        builder.Configuration["ArticleWorker:QueueRetryDelaySeconds"] = "2";
        builder.Services.AddArticlePersistence(sql.GetConnectionString() + ";Initial Catalog=ArticleProcessingTests", 3, TimeSpan.FromSeconds(5));
        builder.Services.AddSingleton<IArticleQueue>(_ => new RabbitMqArticleQueue(
            broker.GetConnectionString(), "worker-test.articles", "worker-test.articles.failed", 250));
        builder.Services.AddHostedService<ArticleWorker>();
        using var host = builder.Build();

        const string owner = "article-owner";
        const string other = "other-user";
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ArticleDbContext>();
            await db.Database.MigrateAsync(token);
            db.Users.AddRange(new ArticleUser { Id = owner }, new ArticleUser { Id = other });
            await db.SaveChangesAsync(token);
        }

        var article = new Article
        {
            Id = Guid.NewGuid(), OwnerId = owner, Title = "Worker title", Body = "Worker body",
            CreatedOn = DateTime.UtcNow, Status = ArticleStatus.Pending
        };
        await host.Services.GetRequiredService<IArticleQueue>().EnqueueAsync(article, token);
        await host.StartAsync(token);
        try
        {
            using var saveTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            saveTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ArticleDbContext>();
            var lookup = scope.ServiceProvider.GetRequiredService<ArticleSaveLookup>();
            Article? saved;
            do
            {
                saved = await db.Articles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == article.Id, saveTimeout.Token);
                if (saved is null)
                {
                    await Task.Delay(100, saveTimeout.Token);
                }
            } while (saved is null);

            Assert.Equal(article.Title, saved.Title);
            Assert.Equal(article.Body, saved.Body);
            Assert.Equal(ArticleStatus.Published, saved.Status);
            Assert.NotNull(saved.ProcessedOn);
            Assert.True(await lookup.IsSavedAsync(article.Id, saveTimeout.Token, owner));
            Assert.False(await lookup.IsSavedAsync(article.Id, saveTimeout.Token, other));

            var catalog = scope.ServiceProvider.GetRequiredService<ArticleCatalogReader>();
            var query = new ArticleCatalogQuery("Worker body", ArticleStatus.Published, ArticleSort.TitleAscending, 1, 1);
            Assert.Empty((await catalog.ListAsync(query, saveTimeout.Token, other)).Items);
            Assert.Null(await catalog.FindAsync(article.Id, saveTimeout.Token, other));
            var firstPage = await catalog.ListAsync(query, saveTimeout.Token, owner);
            Assert.Equal(1, firstPage.TotalCount);
            Assert.Equal(article.Id, Assert.Single(firstPage.Items).Id);
            Assert.Empty((await catalog.ListAsync(query with { Page = 2 }, saveTimeout.Token, owner)).Items);
            Assert.Empty((await catalog.ListAsync(query with { Status = ArticleStatus.Pending }, saveTimeout.Token, owner)).Items);
            var createdDay = DateOnly.FromDateTime(saved.CreatedOn);
            var dateQuery = query with { From = createdDay, To = createdDay };
            Assert.Equal(1, (await catalog.ListAsync(dateQuery, saveTimeout.Token, owner)).TotalCount);
            Assert.Equal(0, (await catalog.ListAsync(dateQuery, saveTimeout.Token, other)).TotalCount);
            Assert.Equal(0, (await catalog.ListAsync(query with { From = createdDay.AddDays(1) }, saveTimeout.Token, owner)).TotalCount);
            Assert.Equal(0, (await catalog.ListAsync(query with { To = createdDay.AddDays(-1) }, saveTimeout.Token, owner)).TotalCount);
            var original = Assert.IsType<VersionedArticle>(await catalog.FindAsync(article.Id, saveTimeout.Token, owner));
            Assert.Equal(article.Body, original.Details.Body);

            var writer = scope.ServiceProvider.GetRequiredService<ArticleWriter>();
            Assert.Equal(ArticleUpdateResult.NotFound,
                await writer.UpdateAsync(article.Id, "Foreign title", "Foreign body", original.RowVersion, saveTimeout.Token, other));
            Assert.Equal(DeleteRequestResult.Requested, await writer.RequestDeletionAsync(article.Id, owner, original.RowVersion, saveTimeout.Token));
            Assert.Equal(ArticleUpdateResult.Updated,
                await writer.UpdateAsync(article.Id, "Edited title", "Edited body", original.RowVersion, saveTimeout.Token, owner));
            Assert.Equal(ArticleUpdateResult.VersionMismatch,
                await writer.UpdateAsync(article.Id, "Stale title", "Stale body", original.RowVersion, saveTimeout.Token, owner));

            var edited = Assert.IsType<VersionedArticle>(await catalog.FindAsync(article.Id, saveTimeout.Token, owner));
            Assert.Equal("Edited title", edited.Details.Title);
            Assert.Equal("Edited body", edited.Details.Body);
            Assert.Equal(original.Details.Status, edited.Details.Status);
            Assert.Equal(original.Details.CreatedOn, edited.Details.CreatedOn);
            Assert.False(original.RowVersion.SequenceEqual(edited.RowVersion));

            var processor = scope.ServiceProvider.GetRequiredService<ArticleArchiveProcessor>();
            Assert.Empty(await processor.FindReadyRequestsAsync(10, saveTimeout.Token));
            Assert.Equal(DeleteRequestResult.NotFound,
                await writer.RequestDeletionAsync(article.Id, other, edited.RowVersion, saveTimeout.Token));
            await ApproveAndResolveAsync();
            Assert.True(await lookup.IsSavedAsync(article.Id, saveTimeout.Token, owner));
            Assert.Equal(DeleteRequestResult.Requested,
                await writer.RequestDeletionAsync(article.Id, owner, edited.RowVersion, saveTimeout.Token));
            await ApproveAndResolveAsync();
            Assert.False(await lookup.IsSavedAsync(article.Id, saveTimeout.Token, owner));
            Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM DeletedArticle WHERE Id = {article.Id} AND OwnerId = {owner}").SingleAsync(saveTimeout.Token));
            Assert.Empty((await catalog.ListActivityAsync(other, null, 1, 20, saveTimeout.Token)).Items);
            var history = await catalog.ListActivityAsync(owner, null, 1, 20, saveTimeout.Token);
            var eventDay = DateOnly.FromDateTime(Assert.Single(history.Items, entry => entry.Category == ActivityCategory.Created).OccurredOn);
            Assert.Equal(1, (await catalog.ListActivityAsync(owner, ActivityCategory.Created, 1, 20, saveTimeout.Token, eventDay, eventDay)).TotalCount);
            Assert.Equal(0, (await catalog.ListActivityAsync(other, ActivityCategory.Created, 1, 20, saveTimeout.Token, eventDay, eventDay)).TotalCount);
            Assert.Equal(0, (await catalog.ListActivityAsync(owner, ActivityCategory.Created, 1, 20, saveTimeout.Token, to: eventDay.AddDays(-1))).TotalCount);
            foreach (var category in new[] { ActivityCategory.Created, ActivityCategory.Viewed, ActivityCategory.Edited,
                ActivityCategory.DeleteRequested, ActivityCategory.DeleteRequestStale, ActivityCategory.Archived })
            {
                Assert.Contains(history.Items, entry => entry.Category == category);
            }

            async Task ApproveAndResolveAsync()
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ArticleDeleteRequests SET Status = 'Approved' WHERE ArticleId = {article.Id} AND Status = 'Pending'", saveTimeout.Token);
                db.ChangeTracker.Clear();
                var request = Assert.Single(await processor.FindReadyRequestsAsync(10, saveTimeout.Token));
                await processor.ResolveAsync(request, saveTimeout.Token);
            }
        }
        finally
        {
            using var shutdownTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await host.StopAsync(shutdownTimeout.Token);
        }
    }
}
