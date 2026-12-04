using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArticleProcessing.Persistence;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddArticlePersistence(this IServiceCollection services, string connectionString,
        int maxRetryCount, TimeSpan maxRetryDelay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetryCount);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxRetryDelay, TimeSpan.Zero);
        services.AddDbContext<ArticleDbContext>(options => options.UseSqlServer(connectionString, sql =>
            sql.EnableRetryOnFailure(maxRetryCount, maxRetryDelay, errorNumbersToAdd: null)));
        services.AddScoped(sp => new ArticleWriter(sp.GetRequiredService<ArticleDbContext>()));
        services.AddScoped(sp => new ArticleSaveLookup(sp.GetRequiredService<ArticleDbContext>()));
        services.AddScoped(sp => new ArticleCatalogReader(sp.GetRequiredService<ArticleDbContext>()));
        services.AddScoped<ArticleArchiveProcessor>();
        return services;
    }
}
