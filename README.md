# Silo Product Recommend

Multimodal product recommendation (issue #1). This commit implements the **foundation**: phase 1 (image metadata and
storage rules) and phase 3 (durable embedding/indexing pipeline), plus a Persian RTL admin panel to operate it.
Search/ranking (phases 4–7) is intentionally not included.

## Layout (Clean Architecture, CQRS)

| Project | Responsibility |
|---|---|
| `Domain` | Entities (`ProductImage`, `ProductImageEmbedding`, `IndexingJob`, `AuditLog`), enums, `AppRoles`. Job state machine lives here. |
| `Application` | CQRS (`ICommand`/`IQuery`, handlers, `Dispatcher`), ports (repositories, `IImageStorage`, `IMultimodalEmbeddingService`), helpers, `IndexingSettings`. No EF, no HTTP. |
| `Persistence` | `ApplicationDbContext` (Identity + domain), EF configurations, repositories, transaction runner, migrations. |
| `Infrastructure` | `LocalImageStorage` (path-traversal safe), `HttpMultimodalEmbeddingService` (**provisional contract**, see below). |
| `Web` | Blazor Server, MudBlazor, Persian + RTL, Identity cookie auth, admin page `/admin/indexing`. |
| `Worker` | `IndexingWorker` background service that drains the job queue. |
| `tests` | xUnit. Real EF Core on in-memory SQLite; fakes for clock, image storage and embedding provider. |

Commands: `RegisterProductImage`, `ProcessNextIndexingJob`, `RecoverAbandonedJobs`, `ReindexProduct`,
`ReindexOutdatedImages`, `RetryFailedJob`. Queries: `GetIndexingOverview`, `GetProductIndexingStatus`.

## How indexing works

1. Catalogue sync calls `RegisterProductImageCommand` (path, hash, size, mime). New image → `Initial` job; changed hash →
   `Reindex` job; unchanged → nothing. At most one active job per image.
2. The worker claims a due job with one conditional `UPDATE` (safe with several workers), calls the embedding port,
   **validates** model id, version, dimensions and finite values, then replaces the image's vectors and completes the job
   in one transaction.
3. Transient errors retry with exponential backoff up to `MaxAttempts`; permanent errors and exhausted retries become
   `Failed` (dead letter). Expired leases (crashed worker) are recovered. Admins can retry failed jobs.
4. Changing `Indexing:ModelId/ModelVersion` makes images "outdated"; **"ایندکس تصاویر قدیمی"** (or worker startup) re-queues them.

## Run

```bash
dotnet tool restore
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "Seed:AdminUserName" "admin"
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "Seed:AdminPassword" "<strong password>"
dotnet run --project src/Silo.ProductRecommend.Web          # Development uses SQLite; migrations + admin seeding run at startup
dotnet run --project src/Silo.ProductRecommend.Worker       # set the same Database__* / Indexing__* / EmbeddingProvider__* values
dotnet test
```

Production: set `Database:Provider=SqlServer`, `Database:ConnectionString`, and the `Indexing`, `ImageStorage`,
`EmbeddingProvider` sections through environment variables/secrets (`appsettings.json` only holds placeholders).

## Things you must decide / adjust (from issue #1 "decisions required")

* **Embedding provider.** `HttpMultimodalEmbeddingService` uses an application-owned placeholder JSON contract
  (documented in the class). When the real provider/model is chosen, change only its private request/response records;
  the port, worker and tests stay. Set `Indexing:ModelId`, `ModelVersion`, `ExpectedDimensions` to match it.
* **No FK to the existing catalogue.** `ProductId` is a plain `bigint`; add the FK if you want it.
* **Migrations are hand-written** (`20261217000000_InitialIdentity`, `20261217000100_AddProductIndexing`) and there is no
  `ApplicationDbContextModelSnapshot` yet. `MigrationTests` verify they apply cleanly and match the EF model. To get a
  snapshot for future `dotnet ef migrations add`, delete both files and run
  `dotnet ef migrations add InitialCreate -p src/Silo.ProductRecommend.Persistence -s src/Silo.ProductRecommend.Web`
  (generates the equivalent schema plus the snapshot).
* **Existing code.** The repository had no UI, tests, migrations or styling rules before this change, so these were created
  from the architecture doc. If you have conventions elsewhere, tell me and I will align.
* Fonts: the UI prefers *Vazirmatn* if installed on the client and falls back to Tahoma (no external CDN).
* Logout is a GET endpoint (as in the architecture doc); switch to POST if you want stricter CSRF behaviour.
