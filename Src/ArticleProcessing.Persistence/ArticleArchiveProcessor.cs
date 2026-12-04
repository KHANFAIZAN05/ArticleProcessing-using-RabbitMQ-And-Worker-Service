using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace ArticleProcessing.Persistence;

public sealed class ArticleArchiveProcessor(ArticleDbContext dbContext)
{
    public Task<List<Guid>> FindReadyRequestsAsync(int batchSize, CancellationToken cancellationToken) =>
        dbContext.DeleteRequests
        .AsNoTracking()
        .Where(row => row.Status == DeleteRequestStatus.Approved ||
              (row.Status == DeleteRequestStatus.Rejected && row.ResolvedOn == null))
            .OrderBy(row => row.RequestedOn)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    public async Task ResolveAsync(Guid id, CancellationToken cancellationToken)
    {
        var request = await dbContext.DeleteRequests.SingleOrDefaultAsync(row => row.Id == id &&
            (row.Status == DeleteRequestStatus.Approved ||
            (row.Status == DeleteRequestStatus.Rejected && row.ResolvedOn == null)), cancellationToken);
       
        if (request is null) return;

        var article = await dbContext.Articles
                     .SingleOrDefaultAsync( row => row.Id == request.ArticleId && row.OwnerId == request.UserId, cancellationToken);
        var now = DateTime.UtcNow;
        ActivityCategory category;
       
        if (request.Status == DeleteRequestStatus.Rejected)
        {
            category = ActivityCategory.DeleteRejected;
        }

        else if (article is not null && dbContext.Entry(article).Property<byte[]>(ArticleDbContext.RowVersionProperty)
            .CurrentValue!.SequenceEqual(request.RequestedVersion))
        {
            dbContext.ArchivedArticles.Add(new DeletedArticle
            {
                Id = article.Id,
                DeleteRequestId = request.Id,
                OwnerId = request.UserId,
                Title = article.Title,
                Body = article.Body,
                CreatedOn = article.CreatedOn,
                ProcessedOn = article.ProcessedOn,
                Status = article.Status,
                ArchivedOn = now
            });
            dbContext.Articles.Remove(article);
            request.Status = DeleteRequestStatus.Completed;
            category = ActivityCategory.Archived;
        }
        else
        {
            request.Status = DeleteRequestStatus.Stale;
            category = ActivityCategory.DeleteRequestStale;
        }

        request.ResolvedOn = now;
       
        var title = article?.Title ?? await dbContext.Audit
            .AsNoTracking()
            .Where(row => row.UserId == request.UserId && row.ArticleId == request.ArticleId && row.Category == ActivityCategory.DeleteRequested)
            .OrderByDescending(row => row.Id)
            .Select(row => row.ArticleTitle)
            .FirstOrDefaultAsync(cancellationToken);

        dbContext.Audit.Add(new UserAudit
        {
            UserId = request.UserId,
            ArticleId = request.ArticleId,
            ArticleTitle = title ?? request.ArticleId.ToString(),
            Category = category,
            OccurredOn = now
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // An edit or another worker won; the next pass rechecks the committed state.
            dbContext.ChangeTracker.Clear();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            dbContext.ChangeTracker.Clear();
            if (!await dbContext.DeleteRequests.AnyAsync(row => row.Id == id && row.Status == DeleteRequestStatus.Completed, cancellationToken))
                throw;
        }
    }
}