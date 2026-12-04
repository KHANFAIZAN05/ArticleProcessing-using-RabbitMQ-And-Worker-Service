namespace ArticleProcessing.API.Endpoints;

internal sealed record ArticleCatalogLimits(int DefaultPageSize, int MaxPageSize, int MaxSearchLength);