using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using Microsoft.AspNetCore.Identity;

namespace ArticleProcessing.Persistence.Data;

public sealed class ArticleUser : IdentityUser
{
}

internal sealed class UserAudit
{
    public long Id { get; set; }
    public required string UserId { get; init; }
    public Guid ArticleId { get; init; }
    public required string ArticleTitle { get; init; }
    public ActivityCategory Category { get; init; }
    public DateTime OccurredOn { get; init; }
}

internal enum DeleteRequestStatus { Pending, Approved, Completed, Stale, Rejected }

internal sealed class ArticleDeleteRequest
{
    public Guid Id { get; init; }
    public Guid ArticleId { get; init; }
    public required string UserId { get; init; }
    public required byte[] RequestedVersion { get; init; }
    public DateTime RequestedOn { get; init; }
    public DeleteRequestStatus Status { get; set; }
    public DateTime? ResolvedOn { get; set; }
}

internal sealed class DeletedArticle
{
    public Guid Id { get; init; }
    public Guid DeleteRequestId { get; init; }
    public required string OwnerId { get; init; }
    public required string Title { get; init; }
    public required string Body { get; init; }
    public DateTime CreatedOn { get; init; }
    public DateTime? ProcessedOn { get; init; }
    public ArticleStatus Status { get; init; }
    public DateTime ArchivedOn { get; init; }
}