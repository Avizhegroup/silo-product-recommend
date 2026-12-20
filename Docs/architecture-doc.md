# Architecture Reference & Project Starter Guide

A domain-agnostic description of the architecture, patterns, identity setup, testing approach, database usage and technology stack of this solution. Use it as a blueprint for new projects. Replace `<App>` with your project name.

---

## 1. Technology Stack

| Concern | Choice |
|---|---|
| Runtime / language | .NET 10, C# (nullable enabled, implicit usings) |
| UI | Blazor Web App, **Interactive Server** render mode (`AddRazorComponents().AddInteractiveServerComponents()`) |
| UI component library | **Telerik UI for Blazor** (`Telerik.UI.for.Blazor`); right-to-left, Persian UI |
| Auth state in UI | `Microsoft.AspNetCore.Components.Authorization` + `AddCascadingAuthenticationState()` |
| Identity | ASP.NET Core Identity (`AddIdentity<ApplicationUser, IdentityRole>`), cookie authentication |
| ORM | Entity Framework Core 10 (Fluent API configurations, migrations) |
| Production DB | SQL Server (`Microsoft.EntityFrameworkCore.SqlServer`) |
| Test DB | SQLite in-memory (`Microsoft.EntityFrameworkCore.Sqlite`) |
| External HTTP | `IHttpClientFactory` named clients for plain HTTP integrations |
| AI access | **OpenAI .NET SDK** against one OpenAI-compatible router (embeddings and chat); LLM steps run as **Microsoft Agent Framework** agents (`Microsoft.Agents.AI.OpenAI`) |
| Background work | `BackgroundService` in a separate `Worker` host (indexing queue) |
| Vector search | exact cosine scan behind `IVectorSearchRepository` (replaceable, see 11.8) |
| Caching | `IMemoryCache` (short-lived state such as OTP codes) |
| Testing | xUnit, `Microsoft.NET.Test.Sdk`, EF Core SQLite in-memory (add `Microsoft.AspNetCore.Mvc.Testing` / bUnit when endpoint or layout tests are needed) |
| Package management | Central Package Management (`Directory.Packages.props`, `ManagePackageVersionsCentrally=true`) |
| Solution format | `.slnx` |
| Logging | `ILogger` built-in providers; file logs in a `logs/` folder |

---

## 2. Solution Layout

```
<App>.slnx
Directory.Packages.props          # all NuGet versions live here
Docs/                             # this document, SQL templates (Docs/sql)
src/
  <App>.Domain/                   # entities, enums (no dependencies)
  <App>.Application/              # use cases, interfaces, DTOs, pure logic
  <App>.Persistence/              # EF Core DbContext, configurations, repositories, migrations
  <App>.Infrastructure/           # adapters to external systems (HTTP APIs, SMS, payment, audit)
  <App>.Web/                      # Blazor host, composition root, endpoints, UI
  <App>.Worker/                   # optional background host(s) sharing Application/Persistence/Infrastructure
tests/
  <App>.Tests/                    # xUnit tests for all layers
```

### Dependency direction

```
Web ───────────► Application ───► Domain
 │                   ▲
 ├──► Persistence ───┤ (implements Application interfaces)
 └──► Infrastructure ┘ (implements Application interfaces)

Worker ──► Application, Persistence, Infrastructure   (second composition root)
```

- **Domain**: references nothing.
- **Application**: references Domain only; declares the ports (interfaces) outer layers implement.
- **Persistence** (EF Core, Identity.EntityFrameworkCore) and **Infrastructure** (`Microsoft.Extensions.Http`): reference Domain + Application.
- **Web** and **Worker**: reference Application, Persistence, Infrastructure; each is a **composition root**.
- **Tests**: reference every project.

Inner layers never reference outer layers. Application code never touches EF Core types, HTTP clients or UI.

---

## 3. Layer Responsibilities

### 3.1 Domain
- `Entities/` – plain POCOs with properties and simple invariants; publicly exposed entities carry a separate public GUID so internal ids never leak into URLs.
- `Enums/` – statuses, types; `AppRoles` constants hold role names.
- No framework dependencies (`ApplicationUser` lives in Persistence because it derives from `IdentityUser`).

### 3.2 Application
- `Interfaces/` – repository interfaces (`I<Entity>Repository`), external ports (`IPaymentGateway`, `ISmsService`, `IAuditService`) and `ITransactionRunner`.
- `Services/` – use-case/orchestration classes (scoped, injected into UI and endpoints).
- `Dtos/` – request/response/read models.
- `Helpers/`, `Constants/` – pure, deterministic logic (calculators, calendar helpers, template renderers, constant keys), free of I/O and easy to unit test.

### 3.3 Persistence
- `ApplicationDbContext : IdentityDbContext<ApplicationUser>` – one context for Identity + domain tables.
- `DbSet<T>` properties are expression-bodied (`=> Set<T>()`).
- `OnModelCreating` calls `base.OnModelCreating` then `ApplyConfigurationsFromAssembly(...)`; one `IEntityTypeConfiguration<T>` per entity.
- `Repositories/` – concrete repositories; they own all queries, `Include`s and `SaveChanges`.
- `EfTransactionRunner` – unit-of-work helper (see 4.4).
- Migrations applied automatically at startup.

### 3.4 Infrastructure
- Adapters implementing Application ports: HTTP gateway clients, SMS sender, audit service; in this solution the OpenAI-SDK embedding adapter, the MAF agents and local image storage/scanning.
- `Options/` – strongly typed settings (`AiRouterOptions`, `EmbeddingOptions`, `LlmOptions`, `ImageStorageOptions`) bound from configuration sections.
- `InfrastructureRegistration` – registers every adapter and the settings objects; also validates the AI configuration.

### 3.5 Web
- `Program.cs` – DI, Identity, cookies, Blazor, middleware, minimal-API endpoints, migrate + seed on startup.
- `Components/` – `Layout/`, `Pages/` grouped by role (`Account/`, `Admin/`, plus role-neutral pages), `Shared/` reusable components (`PageBase`, `StatCard`).
- `Navigation/` – `NavigationItems`: the single source of the role-filtered sidebar.
- `Endpoints/` – minimal-API endpoints, request binder and the API exception handler.
- `Security/` – web-specific helpers/services (registration/OTP flow, account settings, safe return-URL validation, callback URL builder).
- `wwwroot/` – static assets.
- `public partial class Program { }` at the end of `Program.cs` enables `WebApplicationFactory<Program>`.

---

## 4. Design Patterns & Conventions

### 4.1 Clean / Onion architecture
Layers with inward-pointing dependencies; business rules in Domain/Application, framework details outside.

### 4.2 Repository pattern
One interface per aggregate in Application, one EF implementation in Persistence, registered `Scoped`.

### 4.3 Ports & Adapters (Dependency Inversion)
Anything crossing a process boundary (DB, HTTP APIs, SMS, clock) sits behind an Application interface, so services are testable with fakes.

### 4.4 Unit of Work via `ITransactionRunner`
```csharp
public interface ITransactionRunner
{
    Task<T> ExecuteAsync<T>(Func<Task<T>> work);
}
```
The EF implementation opens a transaction on the shared scoped `DbContext`, commits on success, rolls back on exception, and **joins an existing transaction** if one is open (re-entrant). Multi-step atomic operations use it.

### 4.5 Service layer
Scoped `XxxService` classes orchestrate repositories and ports; UI injects services, not repositories.

### 4.6 Options pattern
Settings bound to typed classes (`Configure<T>(section)`) and consumed via `IOptions<T>`. Startup validates critical options and logs warnings (missing credentials, test credentials outside Development).

### 4.7 Named `HttpClient` / SDK clients
Plain HTTP adapters register their own named client (`AddHttpClient(nameof(Adapter), ...)`) with base address/timeout from options. SDK-based adapters (here: the OpenAI client) are created once from options by a small factory that also accepts a transport override, so tests can stub the network.

### 4.8 Idempotent, server-verified external callbacks
- Callback endpoint is anonymous (session may be gone); all inputs are untrusted.
- The service re-verifies results server-to-server before changing state.
- Processing is idempotent and uses `CancellationToken.None` so it completes even if the client disconnects.
- Responses set `Cache-Control: no-store` and `Referrer-Policy: no-referrer`.
- An attempt/event table records each state transition.

### 4.9 Audit logging
`IAuditService` writes who/what/when for important mutations into an `AuditLog` table.

### 4.10 Time abstraction
Use `TimeProvider` instead of `DateTime.Now`; tests inject a fake clock.

### 4.11 Pure calculation helpers
Non-trivial computation is static/pure in Application with thorough unit tests.

### 4.12 Message templates
Message bodies (e.g. SMS) are DB templates identified by constant keys, rendered by a pure renderer with placeholders.

### 4.13 Coding conventions
- Constructor injection; `Scoped` lifetime for services/repositories.
- Async all the way; no sync-over-async.
- Namespaces mirror folders (`<App>.Layer.Folder`).
- XML `<summary>` on public types; comments explain *why* (security/regression-sensitive decisions).

---

## 5. Identity & Security

### 5.1 Setup
- `ApplicationUser : IdentityUser` with extra profile fields (e.g. `FullName`).
- `AddIdentity<ApplicationUser, IdentityRole>` on `ApplicationDbContext` (Identity tables share the database and migrations).
- Password policy: digit required, lowercase required, uppercase and non-alphanumeric not required, min length 6. Tighten for new projects.
- Roles are string constants (`AppRoles`): `Administrator`, `Worker`, `Resident` (rename/extend per project).

### 5.2 Cookie authentication
```csharp
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;   // Lax keeps the session on cross-site top-level returns (e.g. payment redirects); never Strict
    o.ExpireTimeSpan = TimeSpan.FromDays(7);
});
```
Add `Cookie.SecurePolicy = Always` for HTTPS-only production.

### 5.3 Login/logout as minimal-API endpoints
Blazor Server circuits cannot set cookies over SignalR, so sign-in is a plain HTTP form POST:
- `POST /Account/LoginPost` – reads the form, calls `SignInManager.PasswordSignInAsync`, redirects to a **validated** return URL (`ReturnUrlHelper` rejects external/open-redirect URLs) or back with an encoded error.
- `GET /Account/LogoutPost` – `SignOutAsync`, then redirect to login.
- A captcha component protects public forms.
- Consider enabling `lockoutOnFailure: true` for new projects.

### 5.4 Authorization
- Pages use `[Authorize(Roles = "...")]`; folders are organized by role.
- Public pages (login, registration, external callbacks) use `[AllowAnonymous]` / `.AllowAnonymous()`.
- `AddAuthorization()` + cascading authentication state for `<AuthorizeView>`.
- `UseAntiforgery()` enabled.

### 5.5 Seeding (idempotent, on startup)
1. Apply migrations.
2. Create missing roles.
3. Create a default administrator if missing.

The `Seed` section of `appsettings.json` holds the first administrator and optional extra accounts (`Seed:Users`). The repository ships with an **empty** admin password, so there are no default credentials; accounts are created once and never modified afterwards.

### 5.6 Self-service registration / password reset
- One-time code sent by SMS; state stored in `IMemoryCache` with expiry.
- Implemented in a dedicated web service separate from UI components; account settings (profile/password) in another service; both have persistence tests.

### 5.7 HTTP hardening
`UseHsts` (non-Development), `UseHttpsRedirection`, anti-forgery, HttpOnly cookies, `no-store` on sensitive endpoints.

### 5.8 Configuration values and secrets
All settings, including connection strings, API keys and initial passwords, are stored **directly in `appsettings.json`** (and `appsettings.<Environment>.json`). User Secrets are not used. Consequences to respect:
- Treat the files as confidential: do not publish the repository, restrict file-system access on servers, and keep production values out of shared branches.
- Keep placeholders (empty strings, `FILL IN` comments) in the committed template and fill real values per environment.
- The startup code validates the critical values and logs a warning for each missing one; the Worker refuses to start without valid embedding settings.

---

## 6. Database Usage

### 6.1 Providers
- `Database:Provider` and `Database:ConnectionString` configuration keys; production uses **SQL Server**.
- Tests use **SQLite in-memory** with the same `ApplicationDbContext` and configurations.
- Keep Fluent API provider-neutral (avoid SQL-Server-only column types) so tests stay valid.

### 6.2 Modeling rules
- One `IEntityTypeConfiguration<T>` per entity, discovered by `ApplyConfigurationsFromAssembly`.
- Explicit max lengths, required flags, decimal precision, indexes and unique indexes (business uniqueness is enforced in the database too).
- Enums stored as int/string; public GUIDs for external references.
- Header/child entities use explicit relationships and delete behavior.

### 6.3 Migrations
- Live in Persistence; applied at startup via `Database.MigrateAsync()`.
- `PendingModelChangesWarning` is suppressed in `OnConfiguring` (migrations are hand-maintained).
- A migration test applies the whole chain on SQLite.
- Commands (from solution root):
  ```
  dotnet ef migrations add <Name> -p src/<App>.Persistence -s src/<App>.Web
  dotnet ef database update -p src/<App>.Persistence -s src/<App>.Web
  ```
  `dotnet-tools.json` in the Web project pins `dotnet-ef`.

### 6.4 Transactions & concurrency
- Multi-write operations run inside `ITransactionRunner.ExecuteAsync`.
- One scoped `DbContext` per request/circuit scope shared by repositories, so a transaction covers all of them.
- Callback flows rely on status checks + unique constraints to prevent double processing.

### 6.5 Auditing & event tables
`AuditLog` for user actions; append-only event table for external workflow transitions.

---

## 7. Testing Approach

One project, `tests/<App>.Tests`, using **xUnit**.

| Level | Technique |
|---|---|
| Pure unit tests | Call static/pure helpers directly (calculators, renderers, chart-data builders) |
| Service tests with fakes | In-memory fakes of ports: shared fake store, fake repositories, `FakeTx`, `FakeAudit`, `FakePaymentGateway`, `FakeClock : TimeProvider` |
| Integration tests with real EF | `TestBase` builds a `ServiceCollection`, registers `ApplicationDbContext` on **SQLite in-memory**, all repositories/services, creates the schema; fresh DB per test instance |
| Persistence tests | Same base; verify mappings, constraints, round-trips (`*PersistenceTests`) |
| Migration test | Applies the full migration chain to SQLite |
| Adapter tests | `HttpMessageHandler` stubs, no network |
| Endpoint tests | `WebApplicationFactory<Program>` (`Microsoft.AspNetCore.Mvc.Testing`) |
| Web helper tests | Plain unit tests for URL/return-URL helpers |
| Page access tests | Reflection on compiled components: assert `[Authorize]` roles, `[AllowAnonymous]`, `[Route]` templates |
| Layout tests | bUnit rendering to assert markup/structure |

Conventions:
- `TestBase : IDisposable` owns the DB/service provider and disposes the connection.
- Arrange data via repositories/services, not raw SQL.
- Fakes live in a shared `*Fakes.cs`; the fake store clones objects to mimic persistence boundaries.
- Time is controlled with `FakeClock`.
- One test class per feature; names like `Method_Condition_Expected`.
- Security regressions (cookie SameSite, anonymous callback, role access) have explicit tests.
- Run with `dotnet test` from the solution root.

---

## 8. Configuration

`appsettings.json` sections of this solution (complete annotated file: README, section 4.3):

```json
{
  "Database": { "Provider": "SqlServer", "ConnectionString": "..." },
  "AiRouter": { "BaseAddress": "", "ApiKey": "", "TimeoutSeconds": 60, "MaxRetries": 2 },
  "Embedding": { "Model": "perplexity/pplx-embed-v2-context-9b", "ModelVersion": "v2-context-9b-d1024", "Dimensions": 1024, "...": "..." },
  "Llm": { "Model": "", "MaxConcurrency": 2 },
  "Indexing": { "MaxAttempts": 5, "LeaseDuration": "00:10:00", "ScanInterval": "01:00:00", "...": "..." },
  "Recommendation": { "RerankShortlistSize": 10, "RrfK": 60, "...": "..." },
  "ImageStorage": { "RootPath": "" },
  "Seed": { "AdminUserName": "admin", "AdminPassword": "", "Users": [] },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*"
}
```

- `appsettings.<Environment>.json` overrides per environment (Development switches to SQLite). User Secrets are not used.
- Each section maps to an Options class in Infrastructure.

---

## 9. Startup Pipeline (Program.cs order)

1. `AddDbContext` (provider from config).
2. `AddIdentity` + password rules + `ConfigureApplicationCookie`.
3. Register repositories, `ITransactionRunner`, services.
4. `AddMemoryCache`, HTTP clients, adapters, options.
5. `AddRazorComponents().AddInteractiveServerComponents()`, `AddCascadingAuthenticationState`, `AddAuthorization(policies)`, `AddTelerikBlazor`, problem details + API exception handler, health checks, rate limiter.
6. `Build()`; in a scope: `MigrateAsync`, option sanity warnings, seed roles and admin.
7. Middleware: correlation id, exception handler, HSTS (non-Dev), HTTPS redirection, static files, authentication, rate limiter, authorization, anti-forgery.
8. Map health, minimal endpoints (login/logout, recommendations API, admin API) and `MapRazorComponents<App>().AddInteractiveServerRenderMode()`.
9. `app.Run()`; expose `public partial class Program { }`.

---

## 10. Starter Checklist for a New Project

1. Create `<App>.slnx`, `Directory.Packages.props` and the five `src` projects plus the test project with the reference graph from section 2.
2. Add Domain entities/enums and `AppRoles`.
3. Define Application interfaces (repositories, `ITransactionRunner`, external ports) and services.
4. Implement `ApplicationDbContext`, entity configurations, repositories, `EfTransactionRunner`; create the initial migration.
5. Add Infrastructure adapters and Options classes.
6. Compose everything in `Program.cs` (section 9); seed roles/admin from the `Seed` section.
7. Build layouts/pages with **Telerik** components; protect pages with `[Authorize(Roles=...)]` and add admin pages to the role-filtered sidebar (`NavigationItems`).
8. Add tests: `TestBase` (SQLite in-memory), fakes, migration test, page-access tests, endpoint tests.
9. Keep `appsettings.json` values confidential (settings live in the file, not in user secrets); enable `Secure` cookies and HTTPS in production.
10. Add CI: `dotnet restore`, `dotnet build`, `dotnet test`.

---

## 11. This solution: multimodal product recommendation

Sections 1–10 are the reusable blueprint. This section records how the blueprint is applied here (issue #1).
Usage and configuration: `README.md`. Contributor rules: `AGENTS.md`, `DESIGN.md`, `TESTING.md`.

### 11.1 Purpose and scope
Customers describe a product (text), show one (image) or both. The system ranks catalogue products by similarity,
enforces hard constraints (price, stock, brand, currency, activity) in SQL, and uses an LLM only to *understand* the
request and to *re-rank/explain a short list*. Product facts always come from the catalogue.

### 11.2 Projects

| Project | Role | Notable contents |
|---|---|---|
| `Domain` | entities, enums | `ProductImage`, `ProductImageEmbedding`, `IndexingJob` (state machine), `RecommendationRequest`, `EvaluationCase/Run/CaseResult`, `AuditLog`, read-only `CatalogProduct`, `AppRoles` |
| `Application` | use cases, ports, pure logic | CQRS handlers, `RecommendationPipeline`, `IndexingJobScheduler`, ranking/fusion/parsing helpers, settings objects |
| `Persistence` | EF Core | `ApplicationDbContext` (Identity + domain), configurations, repositories, vector search, migrations |
| `Infrastructure` | adapters | OpenAI-SDK embedding adapter, MAF agents, local image storage and scanner, concurrency gates, configuration wiring |
| `Web` | Blazor Server + API | Telerik pages, role-filtered navigation, endpoints, cookie auth |
| `Worker` | background host | `IndexingWorker`: folder scan, recovery of abandoned jobs, indexing loop |

### 11.3 Data model

| Table | Purpose | Key constraints |
|---|---|---|
| `ProductImages` | one row per image file | unique (`ProductId`, `RelativePath`), unique `PublicId`; `ContentHash` detects changes; `IsActive` |
| `ProductImageEmbeddings` | float32 vectors (little-endian `varbinary`) with model id, version, dimensions, chunk index, normalisation, source hash | unique (`ProductImageId`, `ModelId`, `ModelVersion`, `ChunkIndex`); cascade delete |
| `IndexingJobs` | durable queue | index (`Status`, `NextAttemptAt`); `AttemptCount`, `LeaseExpiresAt`, sanitised `LastError` |
| `RecommendationRequests` | history, stored result JSON, timings, `Degraded` | unique `PublicId`; the customer image is **never** stored |
| `EvaluationCases` / `EvaluationRuns` / `EvaluationCaseResults` | labelled dataset and run metrics | results cascade with the run |
| `AuditLogs` | who did what | – |
| ASP.NET Identity tables | users and roles | – |
| `vw_ProductCatalog` (view, **not** migrated) | authoritative product facts | owned by the existing catalogue (`Docs/sql/vw_ProductCatalog.sql`) |

Migrations are hand-written (`InitialIdentity`, `AddProductIndexing`, `AddRecommendations`) without a model snapshot;
`MigrationTests` compare the migrated schema with the EF model.

### 11.4 CQRS surface

| Kind | Name | Purpose |
|---|---|---|
| Command | `RegisterProductImage` | upsert an image by (product, path, hash); queue indexing when new/changed |
| Command | `ScanImageFolder` | scan the folder, register/deactivate images (safety net against empty scans) |
| Command | `ProcessNextIndexingJob`, `RecoverAbandonedJobs` | worker steps |
| Command | `ReindexProduct`, `ReindexOutdatedImages`, `RetryFailedJob` | administrator actions (audited) |
| Command | `RecommendProducts` | run the pipeline, store the result |
| Command | `CreateEvaluationCase`, `SetEvaluationCaseActive`, `RunEvaluation` | evaluation |
| Query | `GetIndexingOverview`, `GetProductIndexingStatus` | indexing dashboards |
| Query | `GetRecommendation`, `GetProductImage` | stored result (owner/admin only), secure image |
| Query | `GetMonitoringSummary`, `ListEvaluationCases`, `ListEvaluationRuns` | monitoring and evaluation |

A small `Dispatcher` resolves `ICommandHandler<,>` / `IQueryHandler<,>` from DI; handlers are registered by assembly scan (`AddApplication`).

### 11.5 Ports (Application) and adapters

| Port | Adapter | Notes |
|---|---|---|
| `IMultimodalEmbeddingService` | `OpenAiMultimodalEmbeddingService` (Infrastructure) | OpenAI SDK protocol method; text as `query`, image as `document`; L2-normalises; classifies errors transient/permanent |
| `IRequirementsExtractor`, `ICandidateReranker` | `MafRequirementsExtractor`, `MafCandidateReranker` over `IChatAgentRunner` → `MafChatAgentRunner` | MAF agents (one per task, stateless turns); prompts are constants, data is passed as tagged blocks |
| `IVectorSearchRepository` | `VectorSearchRepository` (Persistence) | exact cosine scan with a top-N heap |
| `ICatalogRepository` | `CatalogRepository` | hard filters in SQL + in-memory re-check |
| `IImageStorage` / `IProductImageScanner` | `LocalImageStorage` / `LocalImageScanner` | path-traversal-safe reads; streaming SHA-256 and header parsing |
| `IProductImageRepository`, `IIndexingJobRepository`, `IProductImageEmbeddingRepository`, `IRecommendationRepository`, `IEvaluationRepository`, `IAuditService`, `ITransactionRunner` | EF implementations | repositories own `SaveChanges`; `ITransactionRunner` is re-entrant |

### 11.6 Indexing pipeline

```
folder ──ScanImageFolder──► ProductImages ──► IndexingJobs (Pending)
                                                  │ TryClaimNext: one conditional UPDATE (Pending→Processing, lease, attempt+1)
                                                  ▼
                       read file → embed → validate (model, version, dimensions, finite) → replace vectors + complete job (one transaction)
                                                  │
        transient error → Pending + exponential back-off ─┤ permanent error / attempts exhausted → Failed (dead letter)
        worker crash → lease expires → RecoverAbandonedJobs → Pending (or Failed past MaxAttempts)
```

Guarantees: at most one active job per image; unchanged images are never re-indexed; a failed re-index keeps the old
vectors; vectors of different model versions never coexist for an image and are never compared; a rolled-back transaction
clears the EF change tracker so no stale entity is re-inserted.

### 11.7 Recommendation workflow (`RecommendationPipeline`)

1. **Validate** (length, image size, real image type by magic bytes, ranges) – before any paid call.
2. **Requirements** (LLM, optional): structured JSON → parsed defensively → merged into hard filters (explicit request values win; "around" prices are preferences, not constraints).
3. **Embed** text query and/or image (failure here fails the request: 502/503).
4. **Search** per input; keep the best image per product; **RRF** fusion when both inputs exist.
5. **Hard filters** via the catalogue (active, stock, price band, currency, excluded brands).
6. **Re-rank** the first N candidates (LLM, optional; only when the requested page contains them); the model may only order ids it was given.
7. **Respond** from catalogue facts; store the result; record metrics.

Degradation rule: steps 2 and 6 can only *improve* a result retrieval already produced; if they fail, the request succeeds with a warning code (`requirements_extraction_failed`, `rerank_failed`).

### 11.8 Vector search design and scaling
Vectors are stored as float32 blobs, L2-normalised at write time, so cosine similarity = dot product. The search streams
rows of the current model id+version and keeps the best N in a min-heap (`O(rows × dimensions)` per search). It is exact,
simple and needs no database feature. When latency becomes a problem, replace only `VectorSearchRepository` (for example
SQL Server `VECTOR`/`VECTOR_DISTANCE` or an ANN index); the port, handlers and tests stay.

### 11.9 Security model
- **Authentication**: ASP.NET Identity cookie; `/api` answers 401/403 instead of redirecting. Login is a form POST (anti-forgery, lockout after 5 failures for 10 minutes, open-redirect protection).
- **Authorization**: policies `SignedIn` and `AdminOnly`; every routable page declares `[Authorize]` or `[AllowAnonymous]` (enforced by a test); admin pages are also the only ones listed for administrators in the sidebar (`NavigationItems`, enforced by a test).
- **Images**: never served from a public folder; `GetProductImage` checks product/image/active and `nosniff` + private cache headers are set.
- **LLM safety**: customer text and catalogue fields are data inside tagged blocks (tag-splicing is neutralised), instructions are constants, output is parsed strictly, unknown ids are dropped, prices/stock never come from the model.
- **Errors**: RFC 7807 responses with a correlation id; exception details only in logs; AI error bodies are never copied into messages.
- **Abuse limits**: per-user rate limit on search, request size limits, concurrency gates for embeddings and LLM calls.
- **Audit**: administrator mutations write `AuditLogs`.

### 11.10 Observability
`System.Diagnostics.Metrics` meter `Silo.ProductRecommend` (requests, failures, degraded, duration, indexing jobs), `/health`, `X-Correlation-Id` in logs and responses, stored per-request timings feeding `/admin/monitoring`, offline quality tracking through `/admin/evaluation`.

### 11.11 Decisions and trade-offs

| Decision | Reason | Cost / revisit when |
|---|---|---|
| One OpenAI-compatible router for embeddings and LLM | single integration, model choice is configuration | router outage affects both; image input support depends on the router |
| `ModelVersion` is configured by the owner | the router reports none; prevents mixing vector spaces | must be bumped manually |
| Exact vector scan | correct, no extra infrastructure | linear cost; see 11.8 |
| Deterministic C# pipeline, LLM at two bounded points | testable, cheap, predictable; failures degrade | no autonomous multi-step agent behaviour |
| Re-rank sends only the reference image | cost control | candidate thumbnails could be added behind the same port |
| Settings in `appsettings.json` | requested simplicity | file is sensitive; no per-secret rotation tooling |
| Hand-written migrations without snapshot | works without the EF CLI in restricted environments | generate a snapshot before using `dotnet ef migrations add` |
| No user-management UI (accounts via `Seed`) | smallest secure start | add an admin page when accounts change often |
