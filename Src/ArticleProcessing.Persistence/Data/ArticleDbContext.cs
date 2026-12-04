using ArticleProcessing.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ArticleProcessing.Persistence.Data;

public sealed class ArticleDbContext : IdentityDbContext<ArticleUser>
{
    public ArticleDbContext(DbContextOptions<ArticleDbContext> options) :
        base(options)
    {

    }
    public DbSet<Article> Articles => Set<Article>();
    internal DbSet<UserAudit> Audit => Set<UserAudit>();
    internal DbSet<ArticleDeleteRequest> DeleteRequests => Set<ArticleDeleteRequest>();
    internal DbSet<DeletedArticle> ArchivedArticles => Set<DeletedArticle>();

    internal const string RowVersionProperty = "RowVersion";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Article>(article =>
        {
            article.Property<byte[]>(RowVersionProperty).IsRequired().IsRowVersion();
            article.HasOne<ArticleUser>().WithMany().HasForeignKey(row => row.OwnerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserAudit>(audit =>
        {
            audit.ToTable("UserAudit");
            audit.Property(row => row.UserId).HasMaxLength(450);
            audit.Property(row => row.Category).HasConversion<string>();
            audit.HasIndex(row => new { row.UserId, row.OccurredOn, row.Id });
        });

        modelBuilder.Entity<ArticleDeleteRequest>(request =>
        {
            request.ToTable("ArticleDeleteRequests");
            request.Property(row => row.UserId).HasMaxLength(450);
            request.Property(row => row.Status).HasConversion<string>().HasMaxLength(24).IsConcurrencyToken();
            request.Property(row => row.ResolvedOn).IsConcurrencyToken();
            request.Property(row => row.RequestedVersion).HasColumnType("binary(8)");
            request.HasIndex(row => new { row.Status, row.RequestedOn });
            request.HasIndex(row => row.ArticleId).IsUnique().HasFilter("[Status] IN ('Pending', 'Approved')");
        });

        modelBuilder.Entity<DeletedArticle>(archive =>
        {
            archive.ToTable("DeletedArticle");
            archive.Property(row => row.OwnerId).HasMaxLength(450);
            archive.HasIndex(row => row.DeleteRequestId).IsUnique();
        });
    }
}
