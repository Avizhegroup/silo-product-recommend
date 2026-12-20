# DESIGN

Design conventions of this codebase: how screens are built, how code is structured and which patterns to reuse.
The system-level architecture (layers, data model, pipelines, decisions) is in [`Docs/architecture-doc.md`](Docs/architecture-doc.md) (section 11 for this solution); this file is about *how we build things day to day*.

## 1. User interface

### 1.1 Language, direction, fonts
* Persian UI, right to left: `<html lang="fa" dir="rtl">` in `App.razor`; all user-visible text is Persian and lives in the `.razor` files or in `Helpers/PersianLabels.cs` (enum labels, warning codes). Application-layer messages are English technical text and are shown to users only behind a Persian prefix (`PageBase.RunAsync`).
* Font stack in `wwwroot/app.css`: Vazirmatn → Vazir → Tahoma → Segoe UI (no CDN).
* Numbers: `N0` format for counts and prices; dates through `PersianDateFormatter` (Jalali, Iran time zone); product paths and model ids are wrapped in `class="ltr"`.

### 1.2 Components
* **Telerik UI for Blazor only**: `TelerikRootComponent`, `TelerikAppBar`, `TelerikDrawer`, `TelerikGrid`, `TelerikButton`, `TelerikNumericTextBox`, `TelerikTextBox`, `TelerikTextArea`, `TelerikCheckBox`, `TelerikDropDownList`, `TelerikCard`, `TelerikNotification`. Theme: Telerik default (`kendo-theme-default`), loaded in `App.razor`.
* Native HTML is allowed only where a component cannot work: the **login form** is a plain `<form method="post">` (Blazor Server cannot set an auth cookie over SignalR) using Kendo CSS classes (`k-input`, `k-label`) and a `TelerikButton` for submit; the image picker uses Blazor's `InputFile`.
* Reusable pieces go to `Components/Shared`: `PageBase` (behaviour) and `StatCard` (a counter card). Add a shared component when the same markup appears on a second page.

### 1.3 Layout
`MainLayout` = `TelerikRootComponent` → `TelerikAppBar` (menu toggle, title, user name, logout) → `TelerikDrawer` (sidebar, built from `NavigationItems.For(user)`) → content `<main class="app-content">`. Anonymous visitors get the layout without the drawer.

### 1.4 Page anatomy
```razor
@page "/admin/example"
@attribute [Authorize(Roles = AppRoles.Administrator)]
@inherits PageBase
<PageTitle>…</PageTitle>
<TelerikNotification @ref="Notification" />

<h1 class="page-title">…</h1>
… stat cards (div.stat-grid > StatCard) …
… toolbar (div.toolbar > div.field > label.k-label + input component, TelerikButton) …
<h2 class="section-title">…</h2>
… TelerikGrid (Pageable="false" for short lists) or an explanatory sentence when the list is empty …

@code { … RunAsync(async () => { … Dispatcher.SendAsync / QueryAsync … }) … }
```
Rules:
* Pages contain **no business logic**; they call `Dispatcher` and show the result.
* Every action goes through `RunAsync` (busy flag, validation message, generic error notification, logging).
* Disable action buttons while `Busy`; the primary action of a section uses `ThemeColor="@ThemeConstants.Button.ThemeColor.Primary"`, others stay default.
* Feedback: success → `NotifySuccess`, input problem → `NotifyWarning`, neutral → `Notify`; never show exception text.
* Empty and loading states are explicit sentences («هنوز … ثبت نشده است.», «در حال بارگذاری...»); no blank areas.
* Confirmations for destructive actions are not needed today (no destructive page actions exist); add a Telerik dialog if one is introduced.

### 1.5 CSS classes (`wwwroot/app.css`)
`app-content`, `app-user`, `page-title`, `section-title`, `stat-grid`/`stat-value`/`stat-danger`/`stat-caption`, `toolbar`, `field`, `login-box`, `product-grid`/`product-image`/`product-meta`/`product-explain`, `badge-ok`/`badge-no`, `ltr`, small spacing helpers. Reuse these before adding new ones; use logical properties (`margin-inline`, `inset-inline`) so RTL/LTR both work.

### 1.6 Navigation and access
* Sidebar = `NavigationItems` (single source). Administrators see the admin group after a separator.
* Access is enforced by attributes on the page and by API policies; the menu only mirrors it. Unauthenticated users are redirected to `/Account/Login?returnUrl=…`; authenticated users without the role see an inline «دسترسی لازم را ندارید» message.

## 2. Application code

### 2.1 Layering
`Domain` (entities with behaviour) ← `Application` (use cases, ports, pure logic) ← `Persistence` / `Infrastructure` (adapters) ← `Web` / `Worker` (composition roots). Ports are small, named after the capability (`IVectorSearchRepository`, `IImageStorage`), not after the technology.

### 2.2 CQRS templates
```csharp
public sealed record DoSomethingCommand(long Id, string RequestedBy) : ICommand<Result>;

public sealed class DoSomethingHandler(IRepo repo, ITransactionRunner tx, IAuditService audit, TimeProvider clock)
    : ICommandHandler<DoSomethingCommand, Result>
{
    public async Task<Result> HandleAsync(DoSomethingCommand cmd, CancellationToken ct)
    {
        if (cmd.Id <= 0) throw new RequestValidationException("Id must be positive.");     // validate first
        var result = await tx.ExecuteAsync(async () => { /* several writes, one transaction */ return …; });
        await audit.WriteAsync(cmd.RequestedBy, "DoSomething", "Entity", cmd.Id.ToString(), null, ct);
        return result;
    }
}
```
* Commands change state, queries never do (queries read with no-tracking).
* Return DTO records (`Dtos/`), never entities, from handlers that the UI or API consumes.
* Validation errors → `RequestValidationException` (English message); expected "not found" → `null`/`false`, not exceptions.
* Handlers never touch HTTP, EF or SDK types; they use ports.

### 2.3 Pure logic goes to static helpers
Parsing, ranking, fusion, filter merging, validation of model output are static, side-effect-free classes in `Application/Helpers` so they are trivially testable (`RankingMetrics`, `ReciprocalRankFusion`, `FilterMerger`, `SearchRequirementsParser`, `RerankResultParser`, `EmbeddingValidator`, `ImageHeaderReader`).

### 2.4 Failure strategy
| Situation | Behaviour |
|---|---|
| invalid input | 400 / validation notification, nothing external called |
| optional AI step fails | request succeeds, warning code in `Warnings`, metric incremented |
| embedding step fails | request fails: 503 (transient) / 502 (permanent) |
| indexing job fails | transient → retry with exponential back-off; permanent or exhausted → `Failed` with sanitised error |
| worker dies | lease expires → job re-queued |
| unexpected exception | 500 problem document with correlation id; details only in logs |

### 2.5 Conventions
* Async everywhere with `CancellationToken`; `TimeProvider` for time (UTC `DateTime` in entities); no static mutable state.
* Constructor injection with primary constructors; `sealed` classes by default; `record` for DTOs/commands.
* DI lifetimes: handlers, repositories, `DbContext`, pipeline → scoped; settings, OpenAI client, agents runner, gates → singleton.
* Logging with message templates; never log secrets, prompts with customer data, or images.
* Names: `*Handler`, `*Command`, `*Query`, `*Dto`, `*Settings`/`*Options`, `*Repository`; files named after their main type; one namespace per folder.

## 3. Data

* Entities live in `Domain/Entities`; state transitions are methods that guard invalid transitions (`IndexingJob.Complete`, `RegisterFailure`, `ReleaseExpiredLease`, `Requeue`).
* One `IEntityTypeConfiguration<T>` per entity (`Persistence/Configurations`): explicit max lengths, enums stored as `int`, unique indexes for business keys, cascade only from image to its jobs/vectors.
* Dates are UTC `DateTime` (SQLite cannot compare `DateTimeOffset`). Money is `decimal(18,2)`. Large text/JSON columns have no length.
* **Migrations are hand-written** in `Persistence/Migrations`: `[DbContext(typeof(ApplicationDbContext))]`, `[Migration("<yyyyMMddHHmmss>_<Name>")]`, provider-neutral `table.Column<T>(maxLength:, nullable:)` definitions, SQL Server identity + SQLite autoincrement annotations, named `principalColumn:` in foreign keys, both `Up` and `Down`. Names of indexes follow EF's convention (`IX_<Table>_<Columns>`) so the model/migration comparison test passes.
* The catalogue is read through the keyless entity `CatalogProduct` mapped to the view `vw_ProductCatalog`; it is never written and never migrated.
* Vectors: little-endian float32 in `varbinary(max)`, L2-normalised before storing; the row carries model id, version, dimensions and the hash of the source image.

## 4. AI integration rules

1. **Grounding**: product facts only from the catalogue; the LLM chooses and explains among given ids.
2. **Prompts**: constants in `Prompts.cs`; user/catalogue text only as escaped data in tagged blocks (`<customer_request>`, `<requirements>`, `<candidates>`, `<explanation_language>`); `PromptData.Escape` removes tags repeatedly until stable.
3. **Output**: JSON only; extracted from prose/fences, parsed leniently per field, clamped, unknown ids dropped; nothing valid → `LlmOutputException` → degrade.
4. **Cost and load control**: validation before calls, `EmbeddingGate`/`LlmGate` concurrency limits, a re-rank shortlist capped at 20, image-only searches skip the LLM unless configured.
5. **Model identity**: `Embedding:Model`, `Embedding:ModelVersion`, `Embedding:Dimensions` define the vector space; stored with every vector; checked on every result (`EmbeddingValidator`).
6. **Explanations** say what is confirmed and list what is *unverified*; they never state unknown facts.

## 5. Security checklist for new work
- [ ] Page/endpoint has an explicit access rule; admin features use `AdminOnly`.
- [ ] Input validated in the Application layer (size, type by content, ranges).
- [ ] No secret, prompt content or exception text reaches the UI or an error stored for display.
- [ ] Files are accessed only through `IImageStorage`/`IProductImageScanner` (path-traversal safe).
- [ ] State-changing admin actions are audited.
- [ ] Redirect targets pass through `ReturnUrlHelper`.

## 6. Extension points

| To change… | Replace/extend |
|---|---|
| vector search technology | `IVectorSearchRepository` implementation only |
| embedding provider or model | `OpenAiMultimodalEmbeddingService` / `Embedding:*` settings |
| LLM provider | `IChatAgentRunner` implementation (`MafChatAgentRunner`) |
| ranking fusion | `ReciprocalRankFusion` / `RecommendationPipeline.Combine` |
| image source (e.g. object storage) | `IImageStorage` + `IProductImageScanner` |
| catalogue source | the `vw_ProductCatalog` view, or `ICatalogRepository` |
| authentication (e.g. API keys, SSO) | Identity setup in `Program.cs`, policies in `AppPolicies` |
