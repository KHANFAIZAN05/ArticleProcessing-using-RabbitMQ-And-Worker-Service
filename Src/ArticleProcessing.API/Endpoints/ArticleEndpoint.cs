using ArticleProcessing.API.Services;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using static ArticleProcessing.Persistence.ArticleWriter;

namespace ArticleProcessing.API.Endpoints;

public static class ArticleEndpoint
{
    public static void MapEndpoints(IEndpointRouteBuilder app)
    {
        var endpoints = app.MapGroup("").RequireAuthorization(new AuthorizationPolicyBuilder(IdentityConstants.BearerScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !string.IsNullOrWhiteSpace(context.User.FindFirstValue(ClaimTypes.NameIdentifier)))
            .Build());
        endpoints.MapGet("/activity", async (ActivityCategory? category, int? page, int? pageSize, DateOnly? from, DateOnly? to,
            ArticleCatalogLimits limits, ClaimsPrincipal user, HttpResponse response, CancellationToken cancellationToken,
            [FromServices] ArticleCatalogReader? reader = null) =>
        {
            response.Headers.CacheControl = "no-store";
            var number = page ?? 1;
            var size = pageSize ?? limits.DefaultPageSize;
            if (from > to) return Results.BadRequest("From date must be on or before To date.");
            if (number < 1 || size < 1 || size > limits.MaxPageSize ||
                ((long)number - 1) * size > int.MaxValue || (category is { } filter && !Enum.IsDefined(filter)))
                return Results.BadRequest("Invalid activity category or paging parameters.");

            return reader is null
                ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(await reader.ListActivityAsync(OwnerId(user), category, number, size, cancellationToken, from, to));
        });

        endpoints.MapGet("/articles", async (
            string? search, ArticleStatus? status, ArticleSort? sort, int? page, int? pageSize, DateOnly? from, DateOnly? to,
            [FromServices] ArticleCatalogLimits limits, ClaimsPrincipal user, HttpResponse response, CancellationToken cancellationToken,
            [FromServices] ArticleCatalogReader? reader = null) =>
        {
            response.Headers.CacheControl = "no-store";
            var number = page ?? 1;
            var size = pageSize ?? limits.DefaultPageSize;
            var ordering = sort ?? ArticleSort.Newest;
            if (from > to) return Results.BadRequest("From date must be on or before To date.");
            if (number < 1 || size < 1 || size > limits.MaxPageSize ||
                ((long)number - 1) * size > int.MaxValue || search?.Length > limits.MaxSearchLength ||
                !Enum.IsDefined(ordering) || (status is { } filter && !Enum.IsDefined(filter)))
            {
                return Results.BadRequest("Invalid article catalog filters or paging parameters.");
            }

            return reader is null
                ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(await reader.ListAsync(new(search, status, ordering, number, size, from, to), cancellationToken, OwnerId(user)));
        });

        endpoints.MapGet("/articles/{articleId:guid}", async (
            Guid articleId, ClaimsPrincipal user, HttpResponse response, CancellationToken cancellationToken,
            [FromServices] ArticleCatalogReader? reader = null) =>
        {
            response.Headers.CacheControl = "no-store";
            if (reader is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            var article = await reader.FindAsync(articleId, cancellationToken, OwnerId(user));
            if (article is null)
            {
                return Results.NotFound();
            }

            response.Headers.ETag = $"\"{Convert.ToBase64String(article.RowVersion)}\"";
            return Results.Ok(article.Details);
        });

        endpoints.MapPut("/articles/{articleId:guid}", async (Guid articleId, UpdateArticleRequest update,
            HttpRequest request, ClaimsPrincipal user, CancellationToken cancellationToken, [FromServices] ArticleWriter? writer = null) =>
        {
            if (string.IsNullOrWhiteSpace(update.Title) || string.IsNullOrWhiteSpace(update.Body))
            {
                return Results.BadRequest("Title and content are required.");
            }

            if (ValidateIfMatch(request, out var version) is { } preconditionError)
            {
                return preconditionError;
            }

            if (writer is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return await writer.UpdateAsync(articleId, update.Title.Trim(), update.Body, version!, cancellationToken, OwnerId(user)) switch
            {
                ArticleUpdateResult.Updated => Results.NoContent(),
                ArticleUpdateResult.NotFound => Results.NotFound(),
                _ => Results.StatusCode(StatusCodes.Status412PreconditionFailed)
            };
        });

        endpoints.MapPost("/articles/{articleId:guid}/delete-requests", async (Guid articleId, HttpRequest request,
            ClaimsPrincipal user, CancellationToken cancellationToken, [FromServices] ArticleWriter? writer = null) =>
        {
            if (ValidateIfMatch(request, out var version) is { } preconditionError) return preconditionError;
            if (writer is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            return await writer.RequestDeletionAsync(articleId, OwnerId(user), version!, cancellationToken) switch
            {
                DeleteRequestResult.Requested => Results.Accepted(),
                DeleteRequestResult.AlreadyRequested => Results.Conflict(),
                DeleteRequestResult.NotFound => Results.NotFound(),
                _ => Results.StatusCode(StatusCodes.Status412PreconditionFailed)
            };
        });

        endpoints.MapPost("/articles", async (ArticleRequest request, ArticleQueueService queueService, ClaimsPrincipal user,
            CancellationToken cancellationToken) =>
        {
            Guid articleId = Guid.CreateVersion7();

            var article = new Article
            {
                Id = articleId,
                OwnerId = OwnerId(user),
                Title = request.Title,
                Body = request.Body,
                CreatedOn = DateTime.UtcNow,
                Status = ArticleStatus.Pending
            };
            await queueService.ProcessArticleAsync(article, cancellationToken);
            return Results.Accepted($"/articles/{articleId:D}/save-status", article);
        });

        endpoints.MapGet("/articles/{articleId:guid}/save-status", async (
            Guid articleId, ClaimsPrincipal user, HttpResponse response, CancellationToken cancellationToken,
            [FromServices] ArticleSaveLookup? lookup = null) =>
        {
            response.Headers.CacheControl = "no-store";
            if (lookup is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return await lookup.IsSavedAsync(articleId, cancellationToken, OwnerId(user))
                ? Results.NoContent()
                : Results.NotFound();
        });
    }

    private static string OwnerId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("An authenticated article request must include a user ID.");

    private static IResult? ValidateIfMatch(HttpRequest request, out byte[]? version)
    {
        version = null;
        if (!request.Headers.TryGetValue("If-Match", out var ifMatch))
        {
            return Results.StatusCode(StatusCodes.Status428PreconditionRequired);
        }

        version = ParseVersion(ifMatch.ToString());
        return version is null ? Results.BadRequest("Provide a single strong article ETag in If-Match.") : null;
    }

    private static byte[]? ParseVersion(string etag)
    {
        const int rowVersionLength = sizeof(long);
        etag = etag.Trim();
        if (etag.Length < 2 || etag[0] != '"' || etag[^1] != '"')
        {
            return null;
        }

        var version = new byte[rowVersionLength];
        var encoded = etag.AsSpan(1, etag.Length - 2);
        return Convert.TryFromBase64Chars(encoded, version, out var bytesWritten) && bytesWritten == rowVersionLength &&
            encoded.SequenceEqual(Convert.ToBase64String(version)) ? version : null;
    }
}
