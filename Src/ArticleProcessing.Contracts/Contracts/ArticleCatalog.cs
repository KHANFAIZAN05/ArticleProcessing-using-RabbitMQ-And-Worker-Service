using ArticleProcessing.Models;

namespace ArticleProcessing.Contracts.Contracts;

public enum ArticleSort { Newest, Oldest, TitleAscending, TitleDescending }

public sealed record ArticleCatalogQuery(string? Search, ArticleStatus? Status, ArticleSort Sort, int Page, int PageSize,
    DateOnly? From = null, DateOnly? To = null);

public sealed record ArticleSummary(Guid Id, string Title, ArticleStatus Status, DateTime CreatedOn);

public sealed record ArticlePage(IReadOnlyList<ArticleSummary> Items, int TotalCount);

public sealed record ArticleDetailsDto(Guid Id, string Title, string Body, ArticleStatus Status, DateTime CreatedOn);