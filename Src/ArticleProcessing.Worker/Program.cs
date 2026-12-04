using AricleProcessing.Queue.Queue;
using ArticleProcessing.Contracts.Contracts;
using ArticleProcessing.Persistence;
using ArticleProcessing.Worker;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ArticleDb")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:ArticleDb for the Worker.");

var rabbitMqConnection = builder.Configuration.GetConnectionString("RabbitMq")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:RabbitMq for the Worker.");

var queueName = builder.Configuration["RabbitMq:QueueName"]
    ?? throw new InvalidOperationException("Configure RabbitMq:QueueName for the Worker.");

var failedQueueName = builder.Configuration["RabbitMq:FailedQueueName"]
    ?? throw new InvalidOperationException("Configure RabbitMq:FailedQueueName for the Worker.");

var emptyQueueDelayMilliseconds = builder.Configuration.GetRequiredSection("RabbitMq:EmptyQueueDelayMilliseconds").Get<int>();
var sqlRetry = builder.Configuration.GetRequiredSection("SqlRetry");

builder.Services.AddArticlePersistence(connectionString, sqlRetry.GetRequiredSection("MaxRetryCount").Get<int>(),
    TimeSpan.FromSeconds(sqlRetry.GetRequiredSection("MaxRetryDelaySeconds").Get<int>()));
builder.Services.AddSingleton<IArticleQueue>(_ => new RabbitMqArticleQueue(
    rabbitMqConnection, queueName, failedQueueName, emptyQueueDelayMilliseconds));
builder.Services.AddHostedService<ArticleWorker>();
var archive = builder.Configuration.GetRequiredSection("ArticleArchive");
var pollSeconds = archive.GetRequiredSection("PollIntervalSeconds").Get<int>();
var batchSize = archive.GetRequiredSection("BatchSize").Get<int>();
if (pollSeconds < 1 || pollSeconds > (uint.MaxValue - 1) / 1000 || batchSize < 1)
    throw new InvalidOperationException("Configure a valid ArticleArchive poll interval and positive batch size.");
builder.Services.AddSingleton(new ArchiveSettings(TimeSpan.FromSeconds(pollSeconds), batchSize));
builder.Services.AddHostedService<ArticleArchiveWorker>();

var host = builder.Build();
host.Run();
