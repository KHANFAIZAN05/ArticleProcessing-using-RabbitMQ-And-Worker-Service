namespace ArticleProcessing.Contracts.Contracts;

public enum ActivityCategory { Viewed, Created, Edited, DeleteRequested, Archived, DeleteRequestStale, DeleteRejected }

public sealed record ArticleActivity(string ArticleTitle, ActivityCategory Category, DateTime OccurredOn);

public sealed record ArticleActivityPage(IReadOnlyList<ArticleActivity> Items, int TotalCount);