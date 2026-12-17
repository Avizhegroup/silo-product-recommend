using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Infrastructure;
using Silo.ProductRecommend.Persistence;
using Silo.ProductRecommend.Worker.Indexing;

var builder = Host.CreateApplicationBuilder(args);
var config = builder.Configuration;

var database = config.GetSection("Database");
builder.Services.AddPersistence(
    database["Provider"] ?? "SqlServer",
    database["ConnectionString"] ?? throw new InvalidOperationException("Database:ConnectionString is not configured."));

var settings = config.GetSection("Indexing").Get<IndexingSettings>() ?? new IndexingSettings();
var problems = settings.Validate();
if (problems.Count > 0)
{
    throw new InvalidOperationException("Invalid Indexing configuration: " + string.Join(" ", problems));
}

builder.Services.AddSingleton(settings);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config);
builder.Services.AddHostedService<IndexingWorker>();

await builder.Build().RunAsync();
