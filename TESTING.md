# TESTING

How the tests of this repository are organised, how to run them, and how to add new ones.
Architecture: [`Docs/architecture-doc.md`](Docs/architecture-doc.md) · usage: [`README.md`](README.md) · contributor rules: [`AGENTS.md`](AGENTS.md), [`DESIGN.md`](DESIGN.md).

## 1. Principles

* **Real database, fake outside world.** Handlers and repositories run against EF Core on **in-memory SQLite** (real SQL, indexes, transactions). Everything outside the process is a fake: the clock, the image folder, the embedding model, the two LLM steps, the image scanner, and the HTTP transport of the OpenAI SDK.
* **No network, no sleeping, no wall-clock.** Time comes from `FakeClock`; retries and leases are tested by advancing it.
* **Tests describe behaviour**, named as sentences (`ImagesWhoseFileDisappeared_AreDeactivated_AndOthersAreKept`).
* **Guard tests** turn architectural rules into failing tests (see section 6), so a forgotten attribute, menu entry, migration or document fails the build instead of reaching production.
* Tests of the UI markup itself are intentionally absent; the logic the pages call is tested at the Application layer, and the pages' access rules are tested by reflection.

## 2. Running

```bash
dotnet test                                              # everything
dotnet test --filter "FullyQualifiedName~RecommendProductsTests"   # one class
dotnet test --filter "FullyQualifiedName~Silo.ProductRecommend.Tests.Persistence"   # one folder/namespace
dotnet test -v n                                         # verbose
```

The test project references the Web project, which uses `Telerik.UI.for.Blazor`; the package must be restorable (see `nuget.config` and README 4.1). CI runs `dotnet restore`, `dotnet build`, `dotnet test` (`.github/workflows/ci.yml`).

## 3. Layout (`tests/Silo.ProductRecommend.Tests`)

| File | What it covers |
|---|---|
| `Support/TestBase.cs` | shared fixture: SQLite connection, DI container, seeding helpers (section 4) |
| `Support/Fakes.cs` | `FakeClock`, `FakeImageStorage`, `FakeEmbeddingService`, `FakeRequirementsExtractor`, `FakeReranker`, `FakeImageScanner` |
| `Support/StubHttpHandler.cs` | scripted HTTP responses, plugged into the OpenAI SDK as its transport |
| `Domain/DomainTests.cs` | `IndexingJob` state machine (complete, retry, lease expiry, requeue, error sanitising), `ProductImage` |
| `Application/HelperTests.cs` | backoff, vector codec, image path/hash rules, SHA-256, embedding validator, `IndexingSettings` |
| `Application/RecommendationHelperTests.cs` | vector math, image sniffing, rank fusion (RRF), ranking metrics, filters and merging, requirement/re-rank JSON parsers, recommendation ids |
| `Application/ImageHeaderReaderTests.cs` | pixel size from PNG/JPEG/WebP headers, truncated/corrupt input |
| `Application/DispatcherTests.cs` | missing handler, exception unwrapping, every handler registered and resolvable |
| `Application/RegisterProductImageHandlerTests.cs` | create/update/unchanged images, single active job, validation |
| `Application/ScanImageFolderHandlerTests.cs` | folder scan: register, rescan, changes, skipped files, deactivation and its safety nets, audit |
| `Application/ProcessNextIndexingJobHandlerTests.cs` | worker step: success, idempotent re-index, retry/backoff, dead letter, wrong model/dimensions, missing file |
| `Application/RecoverAbandonedJobsHandlerTests.cs` | expired leases, attempt limit |
| `Application/AdminCommandAndQueryTests.cs` | reindex product/outdated, retry failed job, overview and product-status queries |
| `Application/RecommendProductsTests.cs` | the full recommendation workflow, stored history, access to stored results, secure image serving |
| `Application/MonitoringAndEvaluationTests.cs` | monitoring summary, evaluation cases and runs |
| `Persistence/PersistenceTests.cs` | constraints, cascade delete, atomic job claim, transaction runner, audit service |
| `Persistence/CatalogAndVectorSearchTests.cs` | catalogue filters (price, stock, brand, currency), attribute parsing, vector search ordering/isolation/corruption |
| `Persistence/MigrationTests.cs` | migrations apply, migrated schema equals the EF model, `Down` works, the catalogue view is not migrated |
| `Infrastructure/OpenAiEmbeddingServiceTests.cs` | request shape sent through the real OpenAI SDK client, response parsing, error classification, size limits; `ConcurrencyGate` |
| `Infrastructure/HttpMultimodalEmbeddingServiceTests.cs` | typed HTTP embedding adapter request/response shape, bearer authentication, status classification and cancellation |
| `Infrastructure/LlmAgentTests.cs` | prompt construction, injection hardening, parsing of agent output, prompt constants |
| `Infrastructure/LocalImageStorageTests.cs` | safe reads, path traversal rejection |
| `Infrastructure/LocalImageScannerTests.cs` | folder convention, hashing, dimensions, skipped/oversized/corrupt files |
| `Infrastructure/InfrastructureRegistrationTests.cs` | settings derivation from `Embedding`, DI wiring, configuration validation |
| `Web/WebTests.cs` | return-url safety, Persian dates and labels, page access attributes |
| `Web/NavigationAndApiTests.cs` | sidebar per role, authorization policies, request binding, API error mapping, correlation ids |
| `Web/MainLayoutTests.cs` | layout and drawer rendering for anonymous and signed-in users |
| `Web/DatabaseSeederTests.cs` | roles, first administrator, extra users, idempotency |
| `Documentation/DocumentationTests.cs` | documents exist and stay in sync with the code and `appsettings.json` files |

Every `*Tests.cs` file must be listed in this table (a guard test checks it).

## 4. The fixture: `TestBase`

Deriving from `TestBase` gives each test class a fresh in-memory database (EF `EnsureCreated`, plus a table named `vw_ProductCatalog` standing in for the catalogue view) and a DI scope with the real repositories and handlers.

| Member | Use |
|---|---|
| `Dispatcher`, `Db`, `Services` | run commands/queries, inspect the database, resolve any service |
| `Clock` | `FakeClock` (`UtcNow`, `Advance`); shared by handlers and repositories |
| `Storage` | `FakeImageStorage.Files` – put bytes under a relative path (`PutFile`) |
| `Embeddings` | `OnImage`, `OnText`, `ExceptionToThrow`, call counters |
| `Extractor`, `Reranker` | `Result`/`OrderIds`, `Throw`, `Calls`, `LastRequest` |
| `Scanner` | `Entries` the fake folder scan will return, `Throw` |
| `Settings` / `RecSettings` | mutable `IndexingSettings` (model `test-model`/`v1`, 4 dimensions, 3 attempts, 5 min lease) and `RecommendationSettings` (shortlist of 3) |
| `RegisterAsync`, `ProcessAsync`, `RecommendAsync` | shortcuts for the common commands |
| `SeedProductAsync` | complete product: image + normalised vector + catalogue row, bypassing the worker so ranking tests control similarity |
| `AddCatalogRowAsync` | one catalogue row (price, stock, brand, currency, attributes) |
| `Vec`, `Dir`, `Hash`, `JpegBytes` | vector, explicit-direction vector, 64-char hash, minimal JPEG header |

Defaults: text queries embed to `[1,0,0,0]`, images embed to two chunks; seed vectors in ranking tests are chosen so similarities are easy to read (`[1,0,0,0]` → 1.0, `[.8,.6,0,0]` → 0.8, …).

### Stubbing the OpenAI SDK
`OpenAiClientFactory.Create(options, httpClient)` accepts an `HttpClient`; the tests pass one built on `StubHttpHandler`, so the **real SDK pipeline** serialises the request and parses the response while no network is used. Set `AiRouterOptions.MaxRetries = 0` in such tests so error statuses are not retried.

## 5. Conventions

* **Arrange – Act – Assert**, one behaviour per test; use `[Theory]`/`[InlineData]` for input tables.
* **Assert on the database through a no-tracking query** (`Db.X.AsNoTracking()`): some repository operations use `ExecuteUpdate`, which bypasses the EF change tracker, so a tracked entity can be stale.
* **Exact exception types**: `Assert.ThrowsAsync<T>` requires the exact type; use `ThrowsAnyAsync<T>` for a hierarchy.
* **Never** sleep, read the real clock, call a real service or write outside a temp folder; temp folders are deleted in `Dispose`.
* **Each test class owns its data**; tests must not depend on execution order.
* Test text in Persian only where the behaviour is about text (labels, Persian queries); otherwise English identifiers.
* A bug fix starts with a failing test that reproduces it.

## 6. Guard tests (architecture rules as tests)

| Rule | Test |
|---|---|
| every routable page declares `[Authorize]` or `[AllowAnonymous]` | `PageAccessTests.EveryRoutablePage_DeclaresItsAccessExplicitly` |
| every administrator page is in the admin sidebar and invisible to others; every link has a page | `NavigationItemsTests` |
| migrations equal the EF model (tables, columns, indexes) and the catalogue view is not migrated | `MigrationTests` |
| every command/query handler is registered | `DispatcherTests.EveryHandlerInTheApplicationAssembly_IsRegistered_AndResolvable` |
| prompts treat input as data; tag splicing is neutralised | `PromptTests`, `LlmAgentTests` |
| stored vectors are only compared within one model id + version | `VectorSearchRepositoryTests`, `RecommendProductsTests` |
| README, architecture doc, AGENTS/DESIGN/TESTING exist and match code and `appsettings.json` | `DocumentationTests` |
| Web and Worker `appsettings.json` agree on shared sections; no user-secrets usage | `AppSettingsFileTests` |

## 7. Adding tests – recipes

| You add | Also add |
|---|---|
| a command/query | handler tests in `Application/…` (happy path, each validation rule, failure/degrade path, audit if it mutates) |
| an entity or column | persistence test for constraints, a **migration** and an update to `MigrationTests` table lists |
| a repository method | a `Persistence/…` test on SQLite; remember SQLite is case-sensitive and compares decimals through EF functions |
| a page | access attribute test is automatic; add the sidebar entry to `NavigationItems` (its guard test fails otherwise) |
| an API endpoint | binder/handler tests in `Web/NavigationAndApiTests.cs`; keep business rules in the Application layer |
| a setting | a line in both `appsettings.json` files when shared, an explanation in the README table, a test for derived/validated behaviour |
| an LLM prompt or parser | tests with `FakeAgentRunner` (see `LlmAgentTests`): constants unchanged, data tagged, hostile input neutralised, bad output rejected |
| a document change | `DocumentationTests` tells you what to keep in sync |

## 8. Known gaps (what the suite does not prove)

* The **Telerik components** are not rendered in tests (no bUnit); page markup is verified by running the application.
* **SQL Server** behaviour (collation, `decimal` comparison, `varbinary(max)`) is covered through SQLite only; run the migrations against SQL Server once per release.
* The **real router** and models are not called; image-embedding support of your router must be verified manually.
* **Concurrent workers** are covered by the atomic-claim test on one process, not by a multi-process stress test.
* The **login form post** (anti-forgery) is not covered by an HTTP-level test.
* **Performance** of the exact vector scan is not measured by tests.

## 9. When a test fails

* *SQLite-only failure* (works on SQL Server): check case sensitivity (`==` on strings), decimal comparison, `DateTimeOffset` usage (the model uses UTC `DateTime` on purpose).
* *Stale data after a command*: assert with `AsNoTracking()`.
* *Migration/model mismatch*: the message names the table and the differing columns/indexes; update the hand-written migration.
* *Documentation test*: the message states which file lacks which name; update the document, not the test.
