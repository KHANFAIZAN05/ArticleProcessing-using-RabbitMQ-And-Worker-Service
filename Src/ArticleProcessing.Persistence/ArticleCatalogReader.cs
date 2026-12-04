using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace ArticleProcessing.Persistence;

public sealed class ArticleCatalogReader
{
    private readonly ArticleDbContext dbContext;

    internal ArticleCatalogReader(ArticleDbContext dbContext) => this.dbContext = dbContext;

    public async Task<ArticleActivityPage> ListActivityAsync(string ownerId, ActivityCategory? category, int page,
        int pageSize, CancellationToken cancellationToken, DateOnly? from = null, DateOnly? to = null)
    {
        var entries = dbContext.Audit.AsNoTracking().Where(row => row.UserId == ownerId);
        if (category is { } filter) entries = entries.Where(row => row.Category == filter);
        if (from is { } firstDay)
        {
            var start = StartOfDay(firstDay);
            entries = entries.Where(row => row.OccurredOn >= start);
        }
        if (to is { } lastDay && lastDay < DateOnly.MaxValue)
        {
            var end = StartOfDay(lastDay.AddDays(1));
            entries = entries.Where(row => row.OccurredOn < end);
        }
        var count = await entries.CountAsync(cancellationToken);
        var items = await entries.OrderByDescending(row => row.OccurredOn).ThenByDescending(row => row.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(row => new ArticleActivity(row.ArticleTitle, row.Category, row.OccurredOn))
            .ToListAsync(cancellationToken);
        return new ArticleActivityPage(items, count);
    }

    public async Task<ArticlePage> ListAsync(ArticleCatalogQuery request, CancellationToken cancellationToken, string? ownerId = null)
    {
        IQueryable<Article> articles = dbContext.Articles.AsNoTracking();
        if (ownerId is not null)
        {
            articles = articles.Where(article => article.OwnerId == ownerId);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            articles = articles.Where(article => article.Title.Contains(search) || article.Body.Contains(search));
        }

        if (request.Status is { } status)
        {
            articles = articles.Where(article => article.Status == status);
        }
        if (request.From is { } firstDay)
        {
            var start = StartOfDay(firstDay);
            articles = articles.Where(article => article.CreatedOn >= start);
        }
        if (request.To is { } lastDay && lastDay < DateOnly.MaxValue)
        {
            var end = StartOfDay(lastDay.AddDays(1));
            articles = articles.Where(article => article.CreatedOn < end);
        }

        var total = await articles.CountAsync(cancellationToken);
        var ordered = request.Sort switch
        {
            ArticleSort.Oldest => articles.OrderBy(article => article.CreatedOn),
            ArticleSort.TitleAscending => articles.OrderBy(article => article.Title),
            ArticleSort.TitleDescending => articles.OrderByDescending(article => article.Title),
            _ => articles.OrderByDescending(article => article.CreatedOn)
        };

        var items = await ordered.ThenBy(article => article.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(article => new ArticleSummary(article.Id, article.Title, article.Status, article.CreatedOn))
            .ToListAsync(cancellationToken);
        return new ArticlePage(items, total);
    }

    private static DateTime StartOfDay(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public async Task<VersionedArticle?> FindAsync(Guid id, CancellationToken cancellationToken, string? ownerId = null)
    {
        var article = await dbContext.Articles.AsNoTracking()
            .Where(article => article.Id == id && (ownerId == null || article.OwnerId == ownerId))
            .Select(article => new VersionedArticle(
                new ArticleDetailsDto(article.Id, article.Title, article.Body, article.Status, article.CreatedOn),
                EF.Property<byte[]>(article, ArticleDbContext.RowVersionProperty)))
            .SingleOrDefaultAsync(cancellationToken);

        if (ownerId is not null && article is not null)
        {
            dbContext.Audit.Add(new UserAudit { UserId = ownerId, ArticleId = id, ArticleTitle = article.Details.Title,
                Category = ActivityCategory.Viewed, OccurredOn = DateTime.UtcNow });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return article;
    }
}

public sealed record VersionedArticle(ArticleDetailsDto Details, byte[] RowVersion);
