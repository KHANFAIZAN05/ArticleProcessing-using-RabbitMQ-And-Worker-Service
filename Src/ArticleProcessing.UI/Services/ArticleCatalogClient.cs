using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace ArticleProcessing.UI.Services;

public sealed class ArticleCatalogClient(ArticleApiSession session)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter<ArticleStatus>(), new JsonStringEnumConverter<ActivityCategory>() }
    };

    public async Task<ArticleActivityPage> ListActivityAsync(ActivityCategory? category, int page, CancellationToken cancellationToken,
        DateOnly? from = null, DateOnly? to = null)
    {
        using var client = await session.CreateClientAsync();
        var path = QueryHelpers.AddQueryString("/activity", new Dictionary<string, string?>
        {
            ["category"] = category?.ToString(),
            ["from"] = FormatDate(from),
            ["to"] = FormatDate(to),
            ["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
        return await client.GetFromJsonAsync<ArticleActivityPage>(path, JsonOptions, cancellationToken)
            ?? throw new JsonException("The article activity response was empty.");
    }

    public async Task<ArticlePage> ListAsync(ArticleCatalogQuery query, CancellationToken cancellationToken)
    {
        using var client = await session.CreateClientAsync();
        var path = QueryHelpers.AddQueryString("/articles", new Dictionary<string, string?>
        {
            ["search"] = query.Search,
            ["status"] = query.Status?.ToString(),
            ["sort"] = query.Sort.ToString(),
            ["from"] = FormatDate(query.From),
            ["to"] = FormatDate(query.To),
            ["page"] = query.Page.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["pageSize"] = query.PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
        return await client.GetFromJsonAsync<ArticlePage>(path, JsonOptions, cancellationToken)
            ?? throw new JsonException("The article catalog response was empty.");
    }

    private static string? FormatDate(DateOnly? date) =>
        date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<EditableArticle?> GetVersionedArticleAsync(Guid id, CancellationToken cancellationToken)
    {
        using var client = await session.CreateClientAsync();
        using var response = await client.GetAsync($"/articles/{id:D}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var details = await response.Content.ReadFromJsonAsync<ArticleDetailsDto>(JsonOptions, cancellationToken)
            ?? throw new JsonException("The article detail response was empty.");
        return new EditableArticle(details, response.Headers.ETag);
    }

    public async Task<HttpStatusCode> UpdateAsync(Guid id, UpdateArticleRequest update,
        System.Net.Http.Headers.EntityTagHeaderValue version, CancellationToken cancellationToken)
    {
        using var client = await session.CreateClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/articles/{id:D}")
        {
            Content = JsonContent.Create(update)
        };
        request.Headers.IfMatch.Add(version);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> RequestDeletionAsync(Guid id, System.Net.Http.Headers.EntityTagHeaderValue version,
        CancellationToken cancellationToken)
    {
        using var client = await session.CreateClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/articles/{id:D}/delete-requests");
        request.Headers.IfMatch.Add(version);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }
}

public sealed record EditableArticle(ArticleDetailsDto Details, System.Net.Http.Headers.EntityTagHeaderValue? Version);
