using AricleProcessing.Queue.Queue;
using ArticleProcessing.API.Services;
using ArticleProcessing.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Testcontainers.RabbitMq;
using Xunit;

namespace ArticleProcessing.API.IntegrationTests;

public class ArticleEndpointTests
{
    private const string UserId = "integration-owner";

    private static void ConfigureAuthentication(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.PostConfigure<AuthenticationOptions>(options =>
            options.SchemeMap[IdentityConstants.BearerScheme].HandlerType = typeof(TestAuthenticationHandler))
            .AddTransient<TestAuthenticationHandler>());

    public sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(
            Request.Headers.Authorization == "Bearer integration"
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], Scheme.Name)), Scheme.Name))
                : AuthenticateResult.NoResult());
    }

    [Fact]
    public async Task SaveStatusReturnsUnavailableWhenDatabaseIsNotConfigured()
    {
        await using var factory = new WebApplicationFactory<ArticleQueueService>().WithWebHostBuilder(builder => builder
            .UseSetting("TEST_CONTENTROOT_ARTICLEPROCESSING_API", AppContext.BaseDirectory)
            .UseSetting("RabbitMq:Url", "amqp://localhost")
            .UseSetting("RabbitMq:QueueName", "api-test.articles")
            .UseSetting("RabbitMq:FailedQueueName", "api-test.articles.failed")
            .UseSetting("ConnectionStrings:ArticleDb", "")).WithWebHostBuilder(ConfigureAuthentication);
        using var client = factory.CreateClient();
        using var anonymous = await client.GetAsync("/articles");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "integration");
        using var response = await client.GetAsync($"/articles/{Guid.NewGuid():D}/save-status");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var listResponse = await client.GetAsync("/articles?page=1&pageSize=1&sort=Newest&status=Published");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, listResponse.StatusCode);

        using var invalidPaging = await client.GetAsync("/articles?page=0&pageSize=1");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPaging.StatusCode);

        foreach (var path in new[] { "/articles", "/activity" })
        {
            using var sameDay = await client.GetAsync($"{path}?from=2026-11-21&to=2026-11-21");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, sameDay.StatusCode);
            using var reversed = await client.GetAsync($"{path}?from=2026-11-22&to=2026-11-21");
            Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
            using var malformed = await client.GetAsync($"{path}?from=not-a-date");
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        }

        using var missingVersion = await client.PutAsJsonAsync($"/articles/{Guid.NewGuid():D}", new { Title = "Title", Body = "Body" });
        Assert.Equal(HttpStatusCode.PreconditionRequired, missingVersion.StatusCode);

        var articleUrl = $"/articles/{Guid.NewGuid():D}/delete-requests";
        using var missingDeleteVersion = await client.PostAsync(articleUrl, null);
        Assert.Equal(HttpStatusCode.PreconditionRequired, missingDeleteVersion.StatusCode);

        using var invalidDelete = new HttpRequestMessage(HttpMethod.Post, articleUrl);
        invalidDelete.Headers.IfMatch.Add(System.Net.Http.Headers.EntityTagHeaderValue.Any);
        using var invalidDeleteVersion = await client.SendAsync(invalidDelete);
        Assert.Equal(HttpStatusCode.BadRequest, invalidDeleteVersion.StatusCode);
    }

    [Fact]
    public async Task PostReturnsPendingAndPublishesArticle()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = timeout.Token;
        await using var broker = new RabbitMqBuilder().WithImage("rabbitmq:4.1-alpine").Build();
        await broker.StartAsync(token);
        var connectionString = broker.GetConnectionString();
        const string queueName = "api-test.articles";
        const string failedQueueName = "api-test.articles.failed";

        await using var factory = new WebApplicationFactory<ArticleQueueService>().WithWebHostBuilder(builder => builder
            .UseSetting("TEST_CONTENTROOT_ARTICLEPROCESSING_API", AppContext.BaseDirectory)
            .UseSetting("RabbitMq:Url", connectionString)
            .UseSetting("RabbitMq:QueueName", queueName)
            .UseSetting("RabbitMq:FailedQueueName", failedQueueName)).WithWebHostBuilder(ConfigureAuthentication);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", "integration");
        using var response = await client.PostAsJsonAsync("/articles", new { Title = "Integration title", Body = "Integration body", OwnerId = "spoofed" }, token);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        var articleId = body.GetProperty("id").GetGuid();
        Assert.NotEqual(Guid.Empty, articleId);
        Assert.Equal($"/articles/{articleId:D}/save-status", response.Headers.Location?.OriginalString);
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("processedOn").ValueKind);

        await using var queue = new RabbitMqArticleQueue(connectionString, queueName, failedQueueName, 250);
        using var dequeueTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        dequeueTimeout.CancelAfter(TimeSpan.FromSeconds(10));
        await using var delivery = await queue.DequeueAsync(dequeueTimeout.Token);
        Assert.Equal(articleId, delivery.Article.Id);
        Assert.Equal(UserId, delivery.Article.OwnerId);
        Assert.Equal("Integration title", delivery.Article.Title);
        Assert.Equal("Integration body", delivery.Article.Body);
        Assert.Equal(ArticleStatus.Pending, delivery.Article.Status);
        await delivery.AcknowledgeAsync(token);
    }
}
