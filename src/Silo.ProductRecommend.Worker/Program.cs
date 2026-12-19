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

// The worker cannot do anything useful without the embedding model: fail fast with every problem listed.
var problems = InfrastructureRegistration.ValidateAiConfiguration(config, includeLlm: false);
if (problems.Count > 0)
{
    throw new InvalidOperationException("Invalid AI configuration: " + string.Join(" ", problems));
}

builder.Services.AddApplication();
builder.Services.AddInfrastructure(config); // registers IndexingSettings (derived from "Embedding") and the OpenAI-SDK adapter
builder.Services.AddHostedService<IndexingWorker>();

await builder.Build().RunAsync();
