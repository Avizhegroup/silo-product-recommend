# Silo Product Recommend

Multimodal product recommendation (issue #1): customers describe a product, upload a reference image, or both, and get
ranked catalogue products with grounded explanations. Persian, right-to-left UI built with Telerik UI for Blazor.

## What is implemented

| Issue phase | Implemented |
|---|---|
| 1. Image metadata & storage | `ProductImage`, local storage with path-traversal protection, content-hash change detection, **secure image endpoint** |
| 3. Embedding pipeline | durable SQL job queue, atomic claim, leases, retry/backoff, dead letter, model-version aware re-indexing, idempotent vector replacement |
| 4. Retrieval | text query embedding, image query embedding, exact cosine search, best-image-per-product aggregation, **RRF fusion** for text+image, hard filters in SQL |
| 5. Requirements + re-rank | two **Microsoft Agent Framework** agents (requirements extraction, shortlist re-rank with grounded explanations), strict validation of model output, graceful degradation |
| 6. API + UI | `/api/product-recommendations/*`, `/api/products/{id}/images/{id}`, admin endpoints; Telerik pages `/recommend`, `/admin/indexing`, `/admin/evaluation`, `/admin/monitoring` |
| 7. Quality & operations | labelled evaluation sets (recall/precision/nDCG, constraint-violation rate, latency), stored request history, p50/p95 dashboard, OpenTelemetry-compatible metrics, rate limiting, correlation ids, health endpoint, concurrency limits |

## Architecture (Clean Architecture, CQRS)

| Project | Responsibility |
|---|---|
| `Domain` | entities (`ProductImage`, `ProductImageEmbedding`, `IndexingJob`, `RecommendationRequest`, `EvaluationCase/Run/CaseResult`, `AuditLog`, read-only `CatalogProduct`), enums, `AppRoles` |
| `Application` | commands/queries + handlers, `RecommendationPipeline` (the bounded workflow), ports, pure helpers (RRF, metrics, parsers, validators). No EF, no HTTP, no SDKs |
| `Persistence` | EF Core context (Identity + domain), configurations, repositories (incl. vector search and catalogue), migrations |
| `Infrastructure` | **OpenAI .NET SDK** embedding adapter, **MAF** agents, local image storage, concurrency gates, settings wiring |
| `Web` | Blazor Server + Telerik, Identity cookie auth, minimal-API endpoints |
| `Worker` | background indexing service |

### The workflow (one request)

```
validate input (size, sniffed image type, ranges)
 -> [LLM, optional] extract requirements           (MAF agent; failure => warning, continue)
 -> embed text query and/or image                  (OpenAI SDK -> your router; failure => 502/503)
 -> exact cosine search over stored vectors        (same model id AND version only)
 -> best image per product; RRF if text + image
 -> hard filters in SQL (price, stock, brand, currency, active)   <- never delegated to a prompt
 -> [LLM, optional] re-rank + explain the shortlist (MAF agent; failure => warning, continue)
 -> response from catalogue facts; stored for GET by id and monitoring
```

Price, stock and activity always come from the catalogue view. The LLM never supplies product facts, can only
order/explain ids it was given, and "unverified" attributes are reported separately from confirmed ones.

## Configuration (appsettings.json / user-secrets / environment)

Everything goes through your one OpenAI-compatible router:

```jsonc
"AiRouter":  { "BaseAddress": "https://<router>/v1", "ApiKey": "<secret>", "TimeoutSeconds": 60, "MaxRetries": 2 },
"Embedding": { "Model": "perplexity/pplx-embed-v2-context-9b", "ModelVersion": "v2-context-9b-d1024", "Dimensions": 1024,
               "ImageInputType": "document", "QueryInputType": "query" },
"Llm":       { "Model": "<router model id of the Claude model>" }
```

* `Embedding:ModelVersion` is **yours to bump** (the router reports no version). Change it whenever the model, dimensions
  or preprocessing change; click **«ایندکس تصاویر قدیمی»** (or restart the worker) to re-index. Vectors of different
  versions are never compared.
* `IndexingSettings` (model id/version/dimensions) is derived from `Embedding`, so the two cannot drift.
* Set secrets with `dotnet user-secrets` / environment variables (`AiRouter__ApiKey`, `Database__ConnectionString`, `Seed__AdminPassword`).
* Embedding request shape (OpenAI SDK protocol call, `POST {BaseAddress}/embeddings`): text -> `input: "..."`,
  `input_type: "query"`; image -> `input: [{content:[{type:"image_url", image_url:{url:"data:...;base64,..."}}]}]`,
  `input_type: "document"`, always `dimensions: 1024`, `encoding_format: "float"`. If your router rejects `input_type`,
  set it to empty. **Verify image embeddings against your router early**: image input for this model is the
  riskiest assumption (phase-2 gate of the issue).

## Telerik UI for Blazor

The UI uses `Telerik.UI.for.Blazor` 16.0.0 from Telerik's private feed (`nuget.config` is included):

```bash
dotnet nuget update source telerik -u <telerik-account-email> -p <telerik-nuget-key> --store-password-in-clear-text
# license key: save the file from your Telerik account, or set the TELERIK_LICENSE environment variable (CI)
```

## Catalogue view (required)

Product facts are read from `dbo.vw_ProductCatalog`; the column contract and a template are in
`Docs/sql/vw_ProductCatalog.sql`. Adapt it to your real catalogue tables once.

## HTTP API (cookie auth; 401/403, never redirects, for `/api`)

| Method | Path | Who |
|---|---|---|
| POST | `/api/product-recommendations/search` | signed-in; JSON `{query, filters{minPrice,maxPrice,currency,inStockOnly,excludedBrands}, page, pageSize}` or `multipart/form-data` (`query`, `image`, same filters as fields). 30 requests/min per user |
| GET | `/api/product-recommendations/{id}` | owner or administrator |
| GET | `/api/products/{productId}/images/{imageId}` | signed-in (`imageId` is the image's public GUID) |
| POST | `/api/admin/products/{productId}/reindex` | Administrator |
| GET | `/api/admin/products/{productId}/indexing-status` | Administrator |
| GET | `/health` | anonymous |

Errors are RFC 7807 problem responses with a `correlationId`; internal details only go to the logs.

## Run

```bash
dotnet tool restore
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "Seed:AdminUserName" "admin"
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "Seed:AdminPassword" "<strong password>"
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "AiRouter:BaseAddress" "https://<router>/v1"
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "AiRouter:ApiKey" "<key>"
dotnet user-secrets --project src/Silo.ProductRecommend.Web set "Llm:Model" "<claude model id on the router>"
dotnet run --project src/Silo.ProductRecommend.Web      # Development: SQLite; migrations + admin seeding at startup
dotnet run --project src/Silo.ProductRecommend.Worker   # same Database__/AiRouter__/Embedding__ values
dotnet test
```

## Migrations (hand-written, three)

`InitialIdentity`, `AddProductIndexing`, `AddRecommendations`. There is no `ApplicationDbContextModelSnapshot` yet;
`MigrationTests` verify the chain applies and matches the EF model (tables, columns, indexes). To obtain a snapshot for
future `dotnet ef migrations add`, delete the three files and run
`dotnet ef migrations add InitialCreate -p src/Silo.ProductRecommend.Persistence -s src/Silo.ProductRecommend.Web`.
The catalogue view is deliberately **not** created by migrations.

## Scaling vector search

`VectorSearchRepository` is an exact scan: it streams all stored vectors of the current model version and keeps the best
N in a heap. It is correct and needs no extra database features, but cost grows linearly with the number of image chunks
(roughly 4 KB read per chunk at 1024 dims). Measure with your catalogue size; when a search takes too long, replace this
one class (e.g. SQL Server 2025 `VECTOR` + `VECTOR_DISTANCE`, or an ANN index). Handlers and tests do not change.

## Operations

* Metrics (`System.Diagnostics.Metrics`, meter `Silo.ProductRecommend`): `recommendation.requests/failures/degraded/duration`,
  `indexing.jobs`. Add an OpenTelemetry exporter in `Program.cs` to ship them.
* Logs carry a `CorrelationId` (header `X-Correlation-Id`); customer images are never stored, prompts are not logged.
* AI calls are bounded by `Embedding:MaxConcurrency` and `Llm:MaxConcurrency`.

## Known limits / decisions

* No FK from `ProductId` to the catalogue (its schema is not owned here).
* Re-ranking sends the reference image only, not candidate thumbnails (cost; can be added behind the same port).
* Rate limiting is per node (in-memory); use a distributed limiter behind a load balancer.
* Logout is a GET endpoint; the API is cookie-authenticated with `SameSite=Lax`.
