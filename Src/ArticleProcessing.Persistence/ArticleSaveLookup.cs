using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace ArticleProcessing.Persistence;

public sealed class ArticleSaveLookup
{
    private readonly ArticleDbContext _dbContext;

    internal ArticleSaveLookup(ArticleDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> IsSavedAsync(Guid articleId, CancellationToken cancellationToken, string? ownerId = null) =>
        _dbContext.Articles.AnyAsync(article => article.Id == articleId && (ownerId == null || article.OwnerId == ownerId), cancellationToken);
}