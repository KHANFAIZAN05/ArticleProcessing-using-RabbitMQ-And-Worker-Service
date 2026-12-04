namespace ArticleProcessing.UI.Services;

internal sealed record ArticleCatalogSettings(int DefaultPageSize, IReadOnlyList<int> PageSizes, int MaxSearchLength);

public sealed record SaveTrackingSettings(TimeSpan Timeout, TimeSpan PollInterval);