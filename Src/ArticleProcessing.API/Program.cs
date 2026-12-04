using AricleProcessing.Queue.Queue;
using ArticleProcessing.API;
using ArticleProcessing.API.Endpoints;
using ArticleProcessing.API.Services;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Models;
using ArticleProcessing.Persistence;
using ArticleProcessing.Persistence.Data;
using Microsoft.AspNetCore.Identity;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddIdentityApiEndpoints<ArticleUser>(options => options.User.RequireUniqueEmail = true)
    .AddEntityFrameworkStores<ArticleDbContext>();
builder.Services.AddAuthorization();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<ArticleStatus>());
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<ActivityCategory>());
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default);
});

var rabbitMqConnection = builder.Configuration["RabbitMq:Url"]
    ?? throw new InvalidOperationException("Configure RabbitMq:Url for the API.");

var queueName = builder.Configuration["RabbitMq:QueueName"]
    ?? throw new InvalidOperationException("Configure RabbitMq:QueueName for the API.");

var failedQueueName = builder.Configuration["RabbitMq:FailedQueueName"]
    ?? throw new InvalidOperationException("Configure RabbitMq:FailedQueueName for the API.");

var emptyQueueDelayMilliseconds = builder.Configuration.GetRequiredSection("RabbitMq:EmptyQueueDelayMilliseconds").Get<int>();
builder.Services.AddSingleton<IArticleQueue>(_ => new RabbitMqArticleQueue(
    rabbitMqConnection, queueName, failedQueueName, emptyQueueDelayMilliseconds));
builder.Services.AddSingleton<ArticleQueueService>();
builder.Services.AddOpenApi();

var catalog = builder.Configuration.GetRequiredSection("ArticleCatalog");
var limits = new ArticleCatalogLimits(catalog.GetValue<int>("DefaultPageSize"),
    catalog.GetValue<int>("MaxPageSize"), catalog.GetValue<int>("MaxSearchLength"));
if (limits.DefaultPageSize < 1 || limits.MaxPageSize < limits.DefaultPageSize || limits.MaxSearchLength < 1)
{
    throw new InvalidOperationException("Configure positive ArticleCatalog limits with DefaultPageSize at most MaxPageSize.");
}
builder.Services.AddSingleton(limits);

var articleDb = builder.Configuration.GetConnectionString("ArticleDb");
if (!string.IsNullOrWhiteSpace(articleDb))
{
    var sqlRetry = builder.Configuration.GetRequiredSection("SqlRetry");
    builder.Services.AddArticlePersistence(articleDb, sqlRetry.GetRequiredSection("MaxRetryCount").Get<int>(),
        TimeSpan.FromSeconds(sqlRetry.GetRequiredSection("MaxRetryDelaySeconds").Get<int>()));
}

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

ArticleEndpoint.MapEndpoints(app);
app.MapGroup("/account").MapIdentityApi<ArticleUser>();

app.Run();

[JsonSerializable(typeof(ArticleRequest))]
[JsonSerializable(typeof(Article))]
[JsonSerializable(typeof(ArticlePage))]
[JsonSerializable(typeof(ArticleDetailsDto))]
[JsonSerializable(typeof(UpdateArticleRequest))]
[JsonSerializable(typeof(ArticleActivityPage))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}
