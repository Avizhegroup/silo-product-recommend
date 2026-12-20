# AGENTS.md

Instructions for AI coding agents (and a fast orientation for humans) working in this repository.
Read this first; follow the links for depth.

## What this is
**Silo Product Recommend** – a Persian/RTL Blazor Server application (Telerik UI) plus a background Worker that recommends catalogue products from text and/or an image. Embeddings and the LLM are reached through **one OpenAI-compatible router** with the OpenAI .NET SDK; LLM steps are **Microsoft Agent Framework** agents. Data in SQL Server (SQLite in development). .NET 10, C# latest, nullable enabled.

| Document | Contents |
|---|---|
| `README.md` | user guide, administrator guide, API, configuration (full `appsettings.json`), operations |
| `Docs/architecture-doc.md` | architecture rules and this solution's design (section 11) |
| `DESIGN.md` | UI and code design conventions (page template, CQRS templates, data rules) |
| `TESTING.md` | test strategy, fixtures, conventions, guard tests |

## Commands
```bash
dotnet restore && dotnet build
dotnet test                                   # must be green before you finish
dotnet run --project src/Silo.ProductRecommend.Web      # Development uses SQLite (appsettings.Development.json)
dotnet run --project src/Silo.ProductRecommend.Worker
```
`Telerik.UI.for.Blazor` needs a reachable package source and license (see `nuget.config`, README 4.1).

## Repository map
```
src/Silo.ProductRecommend.Domain          entities, enums, AppRoles (no dependencies)
src/Silo.ProductRecommend.Application     handlers (CQRS), ports (Interfaces), RecommendationPipeline, pure helpers, settings
src/Silo.ProductRecommend.Persistence     EF Core context, configurations, repositories, Migrations/
src/Silo.ProductRecommend.Infrastructure  OpenAI-SDK embeddings, MAF agents (Llm/), image storage + scanner, options, DI wiring
src/Silo.ProductRecommend.Web             Blazor pages (Components/), Navigation/, Endpoints/, Security/, Program.cs
src/Silo.ProductRecommend.Worker          IndexingWorker (scan, recover, index)
tests/Silo.ProductRecommend.Tests         xUnit; mirrors the src layout; Support/ has the fixture and fakes
Docs/                                     architecture-doc.md, sql/vw_ProductCatalog.sql
```
Dependency rule: `Domain ← Application ← Persistence/Infrastructure ← Web/Worker`. Application must not reference EF, HTTP, the OpenAI SDK or Telerik.

## Rules you must follow
1. **Business logic lives in Application handlers (or Domain methods), never in pages, endpoints or repositories.** Pages dispatch commands/queries through `PageBase`.
2. **UI = Telerik components only** (plus plain HTML/Kendo CSS classes where noted in DESIGN.md). Persian text, RTL. No other component library.
3. **Every page** has `[Authorize]`, `[Authorize(Roles = AppRoles.Administrator)]` or `[AllowAnonymous]`, and every page that is reachable from the menu is listed in `Navigation/NavigationItems.cs` (admin pages only for administrators). Hiding a link is not security; the attribute is.
4. **Settings live in `appsettings.json`** (Web and Worker). Do **not** introduce user secrets or `UserSecretsId`. Add new settings to the file with a comment, to the README table, and keep the shared sections identical in both files.
5. **Schema changes need a hand-written migration** in `Persistence/Migrations` (`[DbContext]` + `[Migration("yyyyMMddHHmmss_Name")]`, provider-neutral column definitions, `Up` and `Down`), an EF configuration, and an update of `MigrationTests`. There is no snapshot file; `MigrationTests` is the safety net.
6. **Product facts (price, stock, brand, activity) come only from `vw_ProductCatalog`.** Hard constraints are applied in code/SQL, never delegated to a prompt.
7. **LLM code**: instructions are constants (`Infrastructure/Llm/Prompts.cs`); customer/catalogue text is passed as escaped data blocks (`PromptData.Escape`); output is parsed and validated in Application helpers; failure of an LLM step must degrade the result, not fail the request.
8. **Vectors** are only compared within the same `Embedding:Model` + `Embedding:ModelVersion`. Changing the model without bumping `ModelVersion` corrupts search quality.
9. Time through `TimeProvider`, UTC `DateTime` in entities; `CancellationToken` through every async call; no `Task.Run` fire-and-forget; no `DateTime.UtcNow` in handlers.
10. Never put exception messages, AI response bodies, stack traces or secrets into user-visible text or stored job errors (use the sanitising helpers).
11. Keep existing behaviour: do not delete or weaken tests to make a change pass.

## Recipes
**Add an admin page**: create `Components/Pages/Admin/<Name>.razor` with `@page`, `@attribute [Authorize(Roles = AppRoles.Administrator)]`, `@inherits PageBase`, `<TelerikNotification @ref="Notification" />`; add the route to `AdminItems` in `NavigationItems`; build it from the Application query/commands; add handler tests. The guard tests fail if the menu entry or the attribute is missing.

**Add a command/query**: a `record` implementing `ICommand<T>`/`IQuery<T>` and a handler class in `Application/Features/<Area>/…` (constructor injection; handlers are registered by assembly scan). Mutations go through `ITransactionRunner` when they touch several repositories and write an audit entry when an administrator triggers them. Validate input with `RequestValidationException`.

**Add an entity/column**: Domain entity (state changes as methods) → `IEntityTypeConfiguration` (lengths, indexes) → `DbSet` in `ApplicationDbContext` → repository interface in `Application/Interfaces` + EF repository → registration in `PersistenceRegistration` → migration → tests.

**Add an API endpoint**: in `Endpoints/`, group under `RequireAuthorization(AppPolicies.SignedIn | AdminOnly)`; keep the endpoint thin (bind → dispatch → `Results`); exceptions are mapped by `ApiExceptionHandler`.

**Change prompts or models**: edit `Prompts.cs`; update `LlmAgentTests`; for a new embedding model change `Embedding:*` (including `ModelVersion`) in both `appsettings.json` files and follow README 4.7.

**Add a setting**: property on the options/settings class (+ `Validate()` when it can be wrong), both `appsettings.json` files if shared, README table, tests.

## Before you finish (definition of done)
- [ ] `dotnet build` has no errors; `dotnet test` is green.
- [ ] New behaviour has tests; guard tests still pass (pages, menu, migrations, docs).
- [ ] Persian UI text reviewed; no English strings leak into pages (except technical identifiers).
- [ ] README / `Docs/architecture-doc.md` / DESIGN / TESTING updated when behaviour, settings, pages or tests changed (`DocumentationTests` enforces the mechanical parts).
- [ ] No secrets or personal data added to the repository.

## Gotchas
* `IndexingJobRepository.TryClaimNextAsync` uses `ExecuteUpdate` (bypasses the change tracker); reload or use no-tracking reads after it.
* `EfTransactionRunner` clears the change tracker after a rollback; handlers re-read entities they need afterwards.
* SQLite (tests) is case-sensitive for `==`, so brand/currency comparisons are finished in memory (`RecommendationFilters.IsSatisfiedBy`).
* `ImageStorage:RootPath` must exist and be the same for Web and Worker; an **empty** scan never deactivates images.
* Razor `@bind-Value` on Telerik inputs needs matching nullable types (`long?`, `decimal?`, `int?`).
* The catalogue view is not created by migrations; tests create a table with the same name.
