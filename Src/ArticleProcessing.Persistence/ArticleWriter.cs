using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ArticleProcessing.Persistence;

public sealed class ArticleWriter
{
    private readonly ArticleDbContext _dbContext;

    internal ArticleWriter(ArticleDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<ArticleUpdateResult> UpdateAsync(Guid id, string title, string body, byte[] expectedVersion,
        CancellationToken cancellationToken, string? ownerId = null)
    {
        var article = await _dbContext.Articles.SingleOrDefaultAsync(
            article => article.Id == id && (ownerId == null || article.OwnerId == ownerId), cancellationToken);
        if (article is null) return ArticleUpdateResult.NotFound;

        var entry = _dbContext.Entry(article);
        if (!entry.Property<byte[]>(ArticleDbContext.RowVersionProperty).CurrentValue!.SequenceEqual(expectedVersion))
        {
            return ArticleUpdateResult.VersionMismatch;
        }

        article.Title = title;
        article.Body = body;
        entry.Property(row => row.Title).IsModified = true;
        entry.Property(row => row.Body).IsModified = true;
        UserAudit? audit = null;
        if (ownerId is not null)
        {
            audit = new UserAudit { UserId = ownerId, ArticleId = id, ArticleTitle = title,
                Category = ActivityCategory.Edited, OccurredOn = DateTime.UtcNow };
            _dbContext.Audit.Add(audit);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return ArticleUpdateResult.Updated;
        }
        catch (DbUpdateConcurrencyException)
        {
            entry.State = EntityState.Detached;
            if (audit is not null) _dbContext.Entry(audit).State = EntityState.Detached;
            return ArticleUpdateResult.VersionMismatch;
        }
    }

    public async Task<DeleteRequestResult> RequestDeletionAsync(Guid id, string ownerId, byte[] expectedVersion,
        CancellationToken cancellationToken)
    {
        var article = await _dbContext.Articles.AsNoTracking().Where(row => row.Id == id && row.OwnerId == ownerId)
            .Select(row => new { row.Title, Version = EF.Property<byte[]>(row, ArticleDbContext.RowVersionProperty) })
            .SingleOrDefaultAsync(cancellationToken);
        if (article is null) return DeleteRequestResult.NotFound;
        if (!article.Version.SequenceEqual(expectedVersion)) return DeleteRequestResult.VersionMismatch;
        if (await _dbContext.DeleteRequests.AnyAsync(row => row.ArticleId == id &&
            (row.Status == DeleteRequestStatus.Pending || row.Status == DeleteRequestStatus.Approved), cancellationToken))
        {
            return DeleteRequestResult.AlreadyRequested;
        }

        var now = DateTime.UtcNow;
        _dbContext.DeleteRequests.Add(new ArticleDeleteRequest { Id = Guid.CreateVersion7(), ArticleId = id,
            UserId = ownerId, RequestedVersion = expectedVersion, RequestedOn = now, Status = DeleteRequestStatus.Pending });
        _dbContext.Audit.Add(new UserAudit { UserId = ownerId, ArticleId = id, ArticleTitle = article.Title,
            Category = ActivityCategory.DeleteRequested, OccurredOn = now });

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            return DeleteRequestResult.Requested;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return DeleteRequestResult.AlreadyRequested;
        }
    }

    public async Task SaveAsync(Article article, CancellationToken cancellationToken)
    {
        if (await _dbContext.ArchivedArticles.AnyAsync(row => row.Id == article.Id, cancellationToken)) return;
        _dbContext.Articles.Add(article);
        UserAudit? audit = null;
        if (article.OwnerId is { } ownerId)
        {
            audit = new UserAudit { UserId = ownerId, ArticleId = article.Id, ArticleTitle = article.Title,
                Category = ActivityCategory.Created, OccurredOn = DateTime.UtcNow };
            _dbContext.Audit.Add(audit);
        }
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            _dbContext.Entry(article).State = EntityState.Detached;
            if (audit is not null) _dbContext.Entry(audit).State = EntityState.Detached;
            if (!await _dbContext.Articles.AnyAsync(existing => existing.Id == article.Id, cancellationToken) &&
                !await _dbContext.ArchivedArticles.AnyAsync(existing => existing.Id == article.Id, cancellationToken))
            {
                throw;
            }

        }
    }
public enum DeleteRequestResult { Requested, NotFound, VersionMismatch, AlreadyRequested }
}
