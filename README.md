# Silo Product Recommend

A Persian (right-to-left) web application that finds products in your catalogue from a **text description**, a **reference image**, or **both**. It ranks the catalogue by visual/semantic similarity, applies your hard constraints (price, stock, brand), and explains why the top results fit.

This file is the **usage and operations guide**: how to use the application, how to run and configure it, and how to call its API.
Design and architecture are described in [`Docs/architecture-doc.md`](Docs/architecture-doc.md); contributor guides are in [`AGENTS.md`](AGENTS.md), [`DESIGN.md`](DESIGN.md) and [`TESTING.md`](TESTING.md).

## Contents

1. [Part 1 – User guide (searching for products)](#part-1--user-guide-searching-for-products)
2. [Part 2 – Administrator guide](#part-2--administrator-guide)
3. [Part 3 – Using the HTTP API](#part-3--using-the-http-api)
4. [Part 4 – Installation, configuration and operation](#part-4--installation-configuration-and-operation)
5. [Part 5 – Troubleshooting](#part-5--troubleshooting)

---

## Part 1 – User guide (searching for products)

### 1.1 Signing in

1. Open the application address in your browser. You are redirected to **ورود به سامانه** (`/Account/Login`).
2. Enter **نام کاربری** (user name) and **گذرواژه** (password) and press **ورود**.
3. After five wrong passwords in a row the account is locked for 10 minutes and you see
   «حساب کاربری به‌دلیل تلاش‌های ناموفق متعدد موقتاً قفل شد…». Wait and try again, or ask an administrator.
4. Use **خروج** in the top bar to sign out. The ☰ button hides/shows the side menu.

Accounts are created by the administrator (see [2.6](#26-accounts)); there is no self-registration.

### 1.2 The menu

| Menu item | Page | Who sees it |
|---|---|---|
| صفحه اصلی | `/` | everyone signed in |
| جستجوی محصول مشابه | `/recommend` | everyone signed in |
| وضعیت ایندکس محصولات | `/admin/indexing` | administrators |
| ارزیابی کیفیت پیشنهاد | `/admin/evaluation` | administrators |
| پایش و آمار | `/admin/monitoring` | administrators |

If you open a page you are not allowed to see, you get «شما دسترسی لازم برای مشاهده این صفحه را ندارید.» (the stand-alone version of this message is the page `/Account/AccessDenied`).

### 1.3 Searching – `/recommend` («جستجوی محصول مشابه»)

You can search in three ways. At least one of text or image is required.

| You provide | What happens |
|---|---|
| **Text only** («توضیح محصول») | The text is matched against product images by meaning. Details such as budget or colour are understood and used. |
| **Image only** | Products that *look like* the image are returned. |
| **Text + image** | Both searches run and their rankings are merged, so products that match both rank highest. |

**Steps**

1. Write what you want in **توضیح محصول** (max 1000 characters), for example
   `صندلی اداری چرمی مشکی با دسته‌های قابل تنظیم زیر ۵ میلیون تومان`.
2. Optional: choose **تصویر نمونه** (JPEG, PNG or WebP, up to 5 MB). Press **حذف تصویر** to remove it.
3. Optional filters – these are **strict rules**, never suggestions:

   | Field | Meaning |
   |---|---|
   | حداقل قیمت / حداکثر قیمت | only products priced inside the range; products with an unknown price are excluded when a limit is set |
   | واحد پول | only products priced in this currency (e.g. `IRR`) |
   | برندهای مستثنی | brands you never want, separated by commas (`،` or `,`) |
   | فقط موجود | hide products that are out of stock |

4. Press **جستجو**. Results appear as cards, best first. Use **صفحه قبل** / **صفحه بعد** to move through pages.

> When the AI service is available, limits mentioned in your text («زیر ۵ میلیون», «فقط موجود») are also recognised and applied as strict rules. The fields above always win if both are given.

### 1.4 Reading a result card

* **Number and title** – the rank (1 = best match) and product name.
* **Image** – the best-matching picture of the product.
* **برند / دسته** – brand and category from the catalogue.
* **Price and stock** – always from the live catalogue: `{price} {currency}` or «قیمت نامشخص», and **موجود** / **ناموجود**.
* **شباهت: N٪** – how close the match is (100% = identical meaning). It is a ranking aid, not a probability of purchase.
* **Explanation** (for the top few results) – one or two sentences on why the product fits. It only uses facts from the catalogue.
* **تأیید‌نشده در اطلاعات کاتالوگ** – things you asked for that the catalogue data **cannot confirm** (for example a colour seen only in your image). Check these on the product page before buying.

### 1.5 Messages you may see

| Message | Meaning | What to do |
|---|---|---|
| محصولی با این مشخصات پیدا نشد… | no product passed your filters | loosen price/brand/stock filters or rephrase |
| تحلیل هوشمند درخواست انجام نشد؛ نتایج فقط بر اساس شباهت نمایش داده شده‌اند. | the AI step that reads your text failed; results are still valid | use the results, or search again later |
| مرتب‌سازی هوشمند انجام نشد؛ نتایج بر اساس شباهت مرتب شده‌اند. | the AI re-ranking failed; results are in similarity order, without explanations | same as above |
| درخواست نامعتبر است. … | the input was rejected (empty search, text too long, unsupported or oversized image, bad price range) | fix the input and retry |
| خطایی رخ داد. لطفاً دوباره تلاش کنید. | unexpected or temporary error (for example the AI service is unavailable) | retry in a minute; tell an administrator if it persists |

### 1.6 Tips for better results

* Describe **type + key attributes** (material, colour, use) instead of a single word.
* A clear photo of **one product on a plain background** works best; avoid collages and screenshots with a lot of text.
* Combine text and image when the photo shows the style and the text adds what the photo cannot (size, budget, brand).
* Your uploaded image is used only for this search and is **not stored**.
* You can make about 30 searches per minute.

---

## Part 2 – Administrator guide

Administrators have the role **Administrator**. They see the three admin pages in the menu.

### 2.1 How products become searchable

```
image files in the image folder ──scan──► registered images ──worker──► vectors ──► searchable
```

1. **Put image files in the image folder** (`ImageStorage:RootPath`). Layout rule: the **first sub-folder is the product id** from your catalogue.

   ```
   D:\ProductRecommendation\ProductImages\
       10001\front.jpg          -> product 10001
       10001\side\angle-2.png  -> product 10001 (deeper folders are fine)
       10002\main.webp          -> product 10002
       readme.txt, stray.jpg   -> ignored / reported as skipped (not inside a product-id folder)
   ```

   Supported types: JPEG, PNG, WebP (detected from the file content, not the extension), up to 20 MB each.
2. **Scan the folder** – the Worker does this automatically (at start and every `Indexing:ScanInterval`), or press **اسکن پوشه تصاویر** on `/admin/indexing`. New and changed images are queued; unchanged images are skipped; images whose file disappeared are deactivated (an *empty* scan never deactivates anything, to protect against an unmounted drive).
3. **The Worker indexes** queued images (calls the embedding model and stores the vectors). Progress is visible on `/admin/indexing`.
4. When an image is indexed, its product can be found. The product must also exist in the catalogue view (`vw_ProductCatalog`) and be active there.

Replacing a file with different content re-indexes it automatically; renaming or deleting it deactivates the old entry.

### 2.2 `/admin/indexing` – «وضعیت ایندکس تصاویر محصولات»

| Element | Meaning |
|---|---|
| تصاویر فعال | active images, with how many are already indexed by the **current** model version |
| در انتظار / در حال پردازش | queued jobs / jobs being processed right now |
| تکمیل‌شده / ناموفق | finished jobs / jobs that failed permanently or ran out of retries |
| مدل فعلی | model id and version used for new vectors and for searching |
| **بروزرسانی** | reload the numbers |
| **اسکن پوشه تصاویر** | scan the image folder now (see 2.1). The message reports new / changed / unchanged / skipped / deactivated counts |
| **ایندکس تصاویر قدیمی** | queue every image that has no vector for the current model version (use after changing the model, see 4.7) |
| کارهای ناموفق اخیر → **تلاش مجدد** | give a failed job a fresh set of attempts (the error column tells you why it failed) |
| بررسی یک محصول | type a product id → **نمایش وضعیت** lists its images, vectors and last job; **ایندکس مجدد این محصول** re-indexes all its images |

Transient problems (AI service busy, network) are retried automatically with growing delays; only permanent errors (unreadable image, wrong model answer, retries exhausted) end up in the failed list.

### 2.3 `/admin/evaluation` – «ارزیابی کیفیت پیشنهاد محصول»

Measures search quality objectively so you can compare **before and after** a change (new model, new settings).

1. **افزودن نمونه ارزیابی** – add test cases: a name, a search phrase, the ids of the products that are *correct answers* (comma separated), and optionally a maximum price.
   Add 20–50 realistic cases covering your catalogue.
2. **اجرای ارزیابی** – choose the method and **K** (how many top results to judge, default 10), then **اجرا**.
   * `RetrievalOnly` – vector search and filters only (fast, free).
   * `Full` – also uses the AI steps (slower, uses the language model).
3. **اجراهای قبلی** shows one row per run:

   | Column | Meaning (higher is better unless noted) |
   |---|---|
   | Recall | share of the correct products found in the top K |
   | Precision | share of the top K that are correct |
   | nDCG | like precision, but rewards correct products ranked higher |
   | نقض فیلتر | share of returned products that break the case's filters – **must stay 0%** |
   | میانگین / P95 (ms) | average and 95th-percentile response time (lower is better) |

   A case that fails to run is recorded with its error and does not stop the run. Use **غیرفعال کردن** to exclude a case without deleting it.

### 2.4 `/admin/monitoring` – «پایش و آمار پیشنهاد محصول»

Shows the last 24 hours: number of requests, how many were **کاهش‌یافته** (an AI step failed and the result fell back to plain similarity), median and 95th-percentile latency, average embedding and language-model time, and the most recent requests (who, what, how long). Rising degraded counts or latency mean the AI router needs attention.

### 2.5 Everyday administrator tasks

| Task | How |
|---|---|
| Add products/images | copy files into `<productId>/` folders, press **اسکن پوشه تصاویر** (or wait for the Worker) |
| Remove a product's images | delete the files, then scan |
| Re-index one product | `/admin/indexing` → product id → **ایندکس مجدد این محصول** |
| Change the embedding model | see [4.7](#47-changing-the-embedding-model) |
| Check overall quality | `/admin/evaluation` → **اجرا** |
| Look at health | `/admin/monitoring`; `GET /health` for load balancers |

### 2.6 Accounts

There is no user-management page. Accounts are created at start-up from the `Seed` section of `appsettings.json`
(see [4.3](#43-appsettingsjson-web-project)):

* `AdminUserName` / `AdminPassword` – the first administrator.
* `Users` – any number of extra accounts. `"IsAdministrator": true` also grants the Administrator role.

An account is created **once**; if the user name already exists nothing about it changes (so changing a password in the file later has no effect – there is no password-reset feature yet). Passwords need at least 8 characters with an uppercase letter, a lowercase letter and a digit.

---

## Part 3 – Using the HTTP API

The API serves the web pages and can be called by other programs. It uses the same **cookie sign-in** as the browser, and responds with **401/403 status codes** (never redirects) under `/api`. Errors are JSON problem documents (`status`, `title`, `detail`, `correlationId`); quote the `correlationId` when reporting a problem.

| Method | Path | Who |
|---|---|---|
| POST | `/api/product-recommendations/search` | signed-in users, 30 requests/minute per user |
| GET | `/api/product-recommendations/{recommendationId}` | the user who made the search, or an administrator |
| GET | `/api/products/{productId}/images/{imageId}` | signed-in users (`imageId` is the image's public GUID from a search result) |
| POST | `/api/admin/products/{productId}/reindex` | administrators |
| GET | `/api/admin/products/{productId}/indexing-status` | administrators |
| GET | `/health` | anyone |
| POST | `/Account/LoginPost` | anyone (sign-in form post) |
| GET | `/Account/LogoutPost` | anyone (sign-out) |

### 3.1 Signing in from a script

The sign-in form is protected by an anti-forgery token, so fetch the form first (this flow is not covered by the automated tests):

```bash
BASE=https://localhost:6389
curl -sk -c jar.txt "$BASE/Account/Login" -o login.html
TOKEN=$(grep -o '__RequestVerificationToken[^>]*' login.html | grep -o 'value="[^"]*"' | head -1 | cut -d'"' -f2)
curl -sk -b jar.txt -c jar.txt -o /dev/null -w "%{http_code}\n" \
  --data-urlencode "UserName=admin" --data-urlencode "Password=YOUR-PASSWORD" \
  --data-urlencode "__RequestVerificationToken=$TOKEN" --data-urlencode "ReturnUrl=/" \
  "$BASE/Account/LoginPost"          # 302 = signed in; the cookie is in jar.txt
```

### 3.2 Searching

JSON (text only):

```bash
curl -sk -b jar.txt -H "Content-Type: application/json" "$BASE/api/product-recommendations/search" -d '{
  "query": "black leather office chair with adjustable armrests",
  "filters": { "maxPrice": 5000000, "currency": "IRR", "inStockOnly": true, "excludedBrands": ["BrandX"] },
  "page": 1, "pageSize": 10
}'
```

Multipart (text and/or image; the same filters as plain fields):

```bash
curl -sk -b jar.txt "$BASE/api/product-recommendations/search" \
  -F "query=similar to this chair" -F "image=@chair.jpg" \
  -F "maxPrice=5000000" -F "currency=IRR" -F "inStockOnly=true" -F "excludedBrands=BrandX,BrandY" -F "pageSize=10"
```

Response (shortened):

```json
{
  "queryId": "rec-3f9c0b6d2e7a4c1d8b5f0a9e1c2d3b4a",
  "mode": "TextAndImage",
  "requirements": { "summary": "black office chair", "maxPrice": 5000000, "...": "..." },
  "products": [
    { "rank": 1, "productId": 10001, "title": "…", "brand": "…", "category": "…", "price": 4200000, "currency": "IRR",
      "inStock": true, "relevanceScore": 0.91, "imageUrl": "/api/products/10001/images/5a1c…",
      "explanation": "…", "confirmedMatches": ["…"], "unverifiedAttributes": ["…"] }
  ],
  "page": 1, "pageSize": 10, "totalCount": 37,
  "warnings": [], "usedRerank": true,
  "modelId": "perplexity/pplx-embed-v2-context-9b", "modelVersion": "v2-context-9b-d1024",
  "timings": { "embeddingMs": 410, "retrievalMs": 35, "llmMs": 2100, "totalMs": 2600 }
}
```

`warnings` may contain `requirements_extraction_failed` or `rerank_failed` (the result is still valid, see 1.5). Fetch a stored result later with `GET /api/product-recommendations/{queryId}`.

| Status | Meaning |
|---|---|
| 400 | invalid input (`detail` says what) |
| 401 / 403 | not signed in / not allowed |
| 404 | unknown id, or someone else's result |
| 429 | more than 30 searches per minute |
| 502 / 503 | the AI service failed / is temporarily unavailable – retry shortly |

---

## Part 4 – Installation, configuration and operation

### 4.1 Requirements

| Item | Notes |
|---|---|
| .NET 10 SDK / runtime | build and run |
| SQL Server (production) | or SQLite for development (`appsettings.Development.json` already selects it) |
| An OpenAI-compatible AI router | serves the embedding model `perplexity/pplx-embed-v2-context-9b` and a Claude model |
| Telerik UI for Blazor license | package `Telerik.UI.for.Blazor` 16.0.0 and the Telerik license key; make the package reachable through `nuget.config` |
| A folder with product images | see 2.1 |
| The catalogue view `vw_ProductCatalog` | see 4.4 |

### 4.2 First start – checklist

1. Edit `src/Silo.ProductRecommend.Web/appsettings.json` (see 4.3) and fill every value marked `FILL IN`:
   database connection string, `AiRouter` address and key, `Llm:Model`, `ImageStorage:RootPath`, and the `Seed` admin password.
2. Create the catalogue view (4.4).
3. Start the web application – it applies the database migrations and creates the seeded accounts:
   `dotnet run --project src/Silo.ProductRecommend.Web`
4. Copy the same shared sections into `src/Silo.ProductRecommend.Worker/appsettings.json` (4.5) and start the Worker:
   `dotnet run --project src/Silo.ProductRecommend.Worker`
5. Sign in as the administrator, open `/admin/indexing`, press **اسکن پوشه تصاویر**, and watch the counters until the pending jobs reach 0.
6. Open `/recommend` and search.

At start-up the Web application logs a warning for every missing or invalid setting (for example `AiRouter:ApiKey is not configured.`); the Worker refuses to start until the embedding settings are valid.

All settings live in `appsettings.json`; nothing is read from user secrets. Keep the file out of public repositories, restrict who can read it on the server, and note that it contains the database password, the AI key and the initial passwords.

### 4.3 `appsettings.json` (Web project)

`src/Silo.ProductRecommend.Web/appsettings.json` (comments are allowed by the .NET JSON configuration provider):

```jsonc
{
  // =====================================================================================================
  // All settings of the application live in this file. Fill in the values marked "FILL IN" before the first
  // start. Environment-specific overrides go in appsettings.<Environment>.json (e.g. appsettings.Development.json
  // switches the database to SQLite). The Worker has its own appsettings.json: keep the shared sections
  // (Database, AiRouter, Embedding, Indexing, ImageStorage) identical in both files.
  // =====================================================================================================

  // --- Database ----------------------------------------------------------------------------------------
  // Provider: "SqlServer" (production) or "Sqlite" (development). Migrations run automatically at startup.
  "Database": {
    "Provider": "SqlServer",
    "ConnectionString": "Server=localhost;Database=SiloProductRecommend;User Id=sa;Password=CHANGE_ME;TrustServerCertificate=True" // FILL IN
  },

  // --- The AI router (one OpenAI-compatible endpoint for embeddings AND the language model) -------------
  "AiRouter": {
    "BaseAddress": "", // FILL IN: the router's OpenAI base URL, e.g. https://router.example.com/v1
    "ApiKey": "", // FILL IN
    "TimeoutSeconds": 60,
    "MaxRetries": 2
  },

  // --- Embedding model ---------------------------------------------------------------------------------
  "Embedding": {
    "Model": "perplexity/pplx-embed-v2-context-9b",
    // The router reports no model version, so YOU own this value. Change it whenever the model, the
    // dimensions or the preprocessing change; then use "ایندکس تصاویر قدیمی" on /admin/indexing to re-index.
    "ModelVersion": "v2-context-9b-d1024",
    "Dimensions": 1024,
    "ImageInputType": "document", // sent as input_type for images; empty = field omitted
    "QueryInputType": "query", //    sent as input_type for text queries; empty = field omitted
    "MaxImageBytes": 20971520,
    "MaxConcurrency": 4
  },

  // --- Language model (Claude, through the same router) -----------------------------------------------
  "Llm": {
    "Model": "", // FILL IN: the router's model id of the Claude model
    "MaxConcurrency": 2
  },

  // --- Indexing worker behaviour -----------------------------------------------------------------------
  "Indexing": {
    "MaxAttempts": 5,
    "LeaseDuration": "00:10:00",
    "BaseRetryDelay": "00:00:30",
    "MaxRetryDelay": "01:00:00",
    "PollInterval": "00:00:05",
    // How often the Worker scans the image folder for new/changed/removed images ("00:00:00" = only at start-up).
    "ScanInterval": "01:00:00"
  },

  // --- Recommendation behaviour ------------------------------------------------------------------------
  "Recommendation": {
    "DefaultPageSize": 10,
    "MaxPageSize": 50,
    "MaxQueryLength": 1000,
    "MaxQueryImageBytes": 5242880,
    "RetrievalCandidates": 300,
    "RerankShortlistSize": 10,
    "EnableRequirementsExtraction": true,
    "EnableReranking": true,
    "AnalyzeImageOnlyRequests": false,
    "RrfK": 60,
    "ExplanationLanguage": "auto"
  },

  // --- Product images ----------------------------------------------------------------------------------
  // Folder that holds the product image files. Keep it OUTSIDE wwwroot; images are served only through the
  // authorized endpoint /api/products/{productId}/images/{imageId}.
  "ImageStorage": {
    "RootPath": "D:\\ProductRecommendation\\ProductImages" // FILL IN
  },

  // --- First administrator -----------------------------------------------------------------------------
  // Accounts are created once at startup if the user name does not exist (password rules: min 8 chars, upper, lower, digit).
  // Leave AdminPassword empty and no first administrator is created (a warning is logged).
  "Seed": {
    "AdminUserName": "admin",
    "AdminPassword": "", // FILL IN before the first start
    "AdminFullName": "مدیر سیستم",
    // Optional extra accounts, created once at startup (existing user names are left untouched). Example:
    //   "Users": [ { "UserName": "ali", "Password": "Str0ng-Password", "FullName": "علی رضایی", "IsAdministrator": false } ]
    "Users": []
  },

  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*"
}
```

Reference of the less obvious settings:

| Setting | Effect |
|---|---|
| `Database:Provider` | `SqlServer` or `Sqlite`. `appsettings.Development.json` switches Development to SQLite. |
| `AiRouter:BaseAddress` | OpenAI base URL of your router (the part before `/embeddings` and `/chat/completions`, usually ending in `/v1`). |
| `AiRouter:MaxRetries` | automatic retries of the SDK for 429/5xx before the application's own retry logic takes over. |
| `Embedding:Model` | the router's id of the embedding model. |
| `Embedding:ModelVersion` | **your** label of the vector space; bump it on any model/dimension/preprocessing change (4.7). |
| `Embedding:Dimensions` | vector size requested from the router (1024). Stored vectors with another size are ignored. |
| `Embedding:ImageInputType` / `QueryInputType` | sent as `input_type`; empty omits the field (for routers that reject it). |
| `Llm:Model` | router model id of the Claude model used for understanding requests and re-ranking. Empty disables nothing: the AI steps simply fail and the search degrades to plain similarity. |
| `Embedding/Llm:MaxConcurrency` | maximum simultaneous calls to the router, protecting its rate limit. |
| `Indexing:MaxAttempts` | attempts per job before it is marked failed. |
| `Indexing:LeaseDuration` | how long a worker may hold a job before it is considered crashed and re-queued. |
| `Indexing:BaseRetryDelay` / `MaxRetryDelay` | exponential back-off between retries. |
| `Indexing:PollInterval` | idle wait of the Worker between queue checks. |
| `Indexing:ScanInterval` | how often the Worker scans the image folder; `00:00:00` = only at start-up. |
| `Recommendation:RetrievalCandidates` | image vectors taken from the search before grouping by product and filtering. Raise it if strict filters often leave too few results. |
| `Recommendation:RerankShortlistSize` | how many top results get AI re-ranking and explanations (max 20). |
| `Recommendation:EnableRequirementsExtraction` / `EnableReranking` | switch an AI step off to save cost or isolate a problem. |
| `Recommendation:AnalyzeImageOnlyRequests` | also analyse the image with the language model for image-only searches. |
| `Recommendation:RrfK` | smoothing constant of the rank fusion used for text+image searches (60 is the standard value). |
| `Recommendation:ExplanationLanguage` | `auto` (language of the customer's text, Persian if unclear) or a fixed code such as `fa`. |
| `Recommendation:MinSimilarity` | optional (not in the file by default): drop results below this similarity, e.g. `0.25`. |
| `ImageStorage:RootPath` | the image folder (outside `wwwroot`). `ImageStorage:MaxFileBytes` (optional, default 20 MB) limits scanned file size. |
| `Seed:*` | accounts created at start-up (2.6). |

### 4.4 The catalogue view

Prices, stock and activity are **always read from your catalogue**, never from the AI or the vectors. The application expects a view named `dbo.vw_ProductCatalog` with these columns; adapt the template in [`Docs/sql/vw_ProductCatalog.sql`](Docs/sql/vw_ProductCatalog.sql) to your tables:

| Column | Type | Notes |
|---|---|---|
| `ProductId` | bigint | the id used as the image sub-folder name |
| `Title` | nvarchar | shown on cards |
| `Brand`, `Category`, `Description` | nvarchar, nullable | |
| `Price` | decimal(18,2), nullable | |
| `Currency` | nvarchar(10), nullable | e.g. `IRR` |
| `InStock`, `IsActive` | bit | inactive products are never recommended |
| `AttributesJson` | nvarchar(max), nullable | optional `{"color":"black"}` facts used for explanations |

For SQLite development you create a table with the same name and columns yourself (the tests do exactly that).

### 4.5 `appsettings.json` (Worker project)

The Worker writes the vectors the web application searches, so the shared sections must match the Web file exactly. `src/Silo.ProductRecommend.Worker/appsettings.json`:

```jsonc
{
  // =====================================================================================================
  // Settings of the indexing Worker. The shared sections (Database, AiRouter, Embedding, Indexing,
  // ImageStorage) must be identical to the ones in the Web project's appsettings.json: the Worker writes the
  // vectors that the Web application searches. Fill in the values marked "FILL IN".
  // =====================================================================================================

  "Database": {
    "Provider": "SqlServer",
    "ConnectionString": "Server=localhost;Database=SiloProductRecommend;User Id=sa;Password=CHANGE_ME;TrustServerCertificate=True" // FILL IN
  },

  "AiRouter": {
    "BaseAddress": "", // FILL IN
    "ApiKey": "", // FILL IN
    "TimeoutSeconds": 60,
    "MaxRetries": 2
  },

  "Embedding": {
    "Model": "perplexity/pplx-embed-v2-context-9b",
    "ModelVersion": "v2-context-9b-d1024",
    "Dimensions": 1024,
    "ImageInputType": "document",
    "QueryInputType": "query",
    "MaxImageBytes": 20971520,
    "MaxConcurrency": 4
  },

  "Indexing": {
    "MaxAttempts": 5,
    "LeaseDuration": "00:10:00",
    "BaseRetryDelay": "00:00:30",
    "MaxRetryDelay": "01:00:00",
    "PollInterval": "00:00:05",
    // How often the Worker scans the image folder for new/changed/removed images ("00:00:00" = only at start-up).
    "ScanInterval": "01:00:00"
  },

  "ImageStorage": {
    "RootPath": "D:\\ProductRecommendation\\ProductImages" // FILL IN
  },

  "Logging": {
    "LogLevel": {
      "Default": "Information"
    }
  }
}
```

Run one Worker instance per environment (several are safe: jobs are claimed atomically). While a folder scan runs, indexing pauses, so a very large first scan delays the first jobs.

### 4.6 Deployment notes

* Host the Web project behind HTTPS (reverse proxy such as IIS/nginx); WebSockets must be allowed (Blazor Server uses SignalR). Production cookies require HTTPS.
* Run the Worker as a service (Windows Service/systemd) with the same configuration values.
* The image folder must be readable by both processes; the web process serves images through the authorized endpoint only.
* Health: `GET /health`. Metrics are emitted with `System.Diagnostics.Metrics` (meter `Silo.ProductRecommend`: `recommendation.requests`, `recommendation.failures`, `recommendation.degraded`, `recommendation.duration`, `indexing.jobs`); add an OpenTelemetry exporter to ship them.
* Logs include a `CorrelationId` that is also returned in the `X-Correlation-Id` response header.
* Back up the database: it holds the vectors, history and accounts (vectors can be rebuilt from the images, but it takes time and AI calls).

### 4.7 Changing the embedding model

1. Edit `Embedding:Model` (and `Dimensions` if needed) **and** `Embedding:ModelVersion` in **both** `appsettings.json` files.
2. Restart Web and Worker. The Worker queues images that have no vectors for the new version at start-up (or press **ایندکس تصاویر قدیمی**).
3. Until re-indexing finishes, searches only see images already indexed with the new version – results are incomplete. Watch `/admin/indexing`.
4. Run an evaluation (2.3) and compare with the previous run.

---

## Part 5 – Troubleshooting

| Symptom | Likely cause and fix |
|---|---|
| Startup log: `AiRouter:BaseAddress must be an absolute URL` / `ApiKey is not configured` | fill the `AiRouter` section |
| `/recommend` shows «خطایی رخ داد» for every search | router unreachable or wrong key/model – check `AiRouter` and the server log (use the `correlationId`) |
| Search always returns nothing | nothing indexed yet (`/admin/indexing`: تصاویر فعال vs ایندکس‌شده), products missing/inactive in `vw_ProductCatalog`, filters too strict, or `Embedding:ModelVersion` changed without re-indexing |
| Scan reports many «ردشده» | files outside `<productId>/` folders, unsupported/corrupt images, or files larger than `ImageStorage:MaxFileBytes` |
| Scan message about no files found | `ImageStorage:RootPath` is wrong or the drive is not mounted; nothing was deactivated |
| Jobs keep failing with «Unexpected model…» or «Unexpected vector size…» | `Embedding:Model/Dimensions` do not match what the router returns |
| Jobs failing with HTTP 4xx | the router rejects image input or `input_type`; try an empty `ImageInputType`, check the model supports images |
| Many `rerank_failed` / `requirements_extraction_failed` warnings | `Llm:Model` empty/wrong or the language model unavailable; searches still work |
| Cannot sign in | wrong password (5 failures lock the account for 10 minutes); the first administrator exists only if `Seed:AdminPassword` was filled before the first start |
| Page missing from the menu | you are not an administrator |
