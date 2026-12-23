# Tasks: Public Episode List API & HybridCache Integration

This task breakdown translates the public episode API specification and generic `HybridCache` architecture into modular, sequential implementation tasks. Every task is structured to maximize system utility—delivering sub-millisecond query performance, bulletproof domain invariants, zero-stampede cache protection, and complete SEO URL consolidation—with rigorous test review and validation criteria at each stage.

---

## Task List Summary

- [x] **Task 1: Domain Value Objects & Invariant Modeling** (`EpisodeSlug`, `GuestInfo`, `Episode`, `Category`)
- [x] **Task 2: Persistence Configuration & EF Core Migrations** (`EpisodeModelBuilder`, `CategoryModelBuilder`)
- [x] **Task 3: Generic HybridCache Infrastructure Abstraction** (`ICacheService`, `HybridCacheService`)
- [x] **Task 4: Public Episode Contracts, Validation Guardrails & Query Engine** (`DTOs`, `Validator`, `EpisodeRepository`)
- [x] **Task 5: Application Service Public Operations & Cache Orchestration** (`IEpisodeService`, `EpisodeService`)
- [x] **Task 6: Public API Controller, SEO Canonical Redirects & HTTP Caching** (`Public/EpisodesController`)
- [x] **Task 7: Test Suite Review, Regression Validation & Build Verification** (`dotnet build`, `dotnet test`)

---

## Detailed Task Breakdown

### Task 1: Domain Value Objects & Invariant Modeling

**Goal:** Establish immutable domain primitives and enforce business invariants at the core domain layer before data persistence, preventing corrupted states and invalid route parameters.

#### Implementation Details
1. Create `EpisodeSlug` Value Object in `src/cafedebug-backend.domain/Podcasts/EpisodeSlug.cs`:
   - Enforce kebab-case regex: `^[a-z0-9]+(-[a-z0-9]+)*$`.
   - Enforce maximum length of 150 characters.
   - Enforce non-numeric invariant (`int.TryParse` check fails) to prevent routing collisions with legacy numeric IDs.
   - Return `Result<EpisodeSlug>` on factory creation (`Create`).
2. Create `GuestInfo` Value Object in `src/cafedebug-backend.domain/Podcasts/GuestInfo.cs`:
   - Require non-empty guest `Name` (max 150 characters).
   - Normalize empty or whitespace `AvatarUrl` strings to `null`.
3. Update `Episode` Entity in `src/cafedebug-backend.domain/Podcasts/Episode.cs`:
   - Add properties: `Slug` (`string`), `DurationSeconds` (`int`), `AudioUrl` (`string`), `Guest` (`GuestInfo?`).
   - Add domain methods: `SetSlug(EpisodeSlug slug)`, `SetDuration(int durationSeconds)` with `durationSeconds > 0` guard, and `SetGuest(GuestInfo? guest)`.
4. Update `Category` Entity in `src/cafedebug-backend.domain/Podcasts/Category.cs`:
   - Add `Key` property (`string`), normalized to lowercase alphanumeric slug.
5. Update `EpisodeError` in `src/cafedebug-backend.domain/Podcasts/Errors/EpisodeError.cs`:
   - Add error definitions: `InvalidSlug`, `InvalidDuration`, `InvalidGuestName`, `NotFoundBySlug`.

#### Test Review & Validation
- **Unit Tests to Create:**
  - `tests/cafedebug.backend.api.test/Application/Podcasts/Domain/EpisodeSlugTests.cs`:
    - `Create_WhenValidKebabCase_ReturnsSuccess`: Asserts valid slug generation.
    - `Create_WhenEmptyOrWhitespace_ReturnsInvalidSlugError`: Asserts failure on empty input.
    - `Create_WhenContainsUppercaseOrSpecialChars_ReturnsInvalidSlugError`: Asserts kebab-case enforcement.
    - `Create_WhenExceedsMaxLength_ReturnsInvalidSlugError`: Asserts boundary constraint (> 150 chars).
    - `Create_WhenPurelyNumeric_ReturnsInvalidSlugError`: Asserts rejection of numbers (e.g., `"2026"`).
  - `tests/cafedebug.backend.api.test/Application/Podcasts/Domain/GuestInfoTests.cs`:
    - `Create_WhenNameAndAvatarProvided_ReturnsGuestInfoWithTrimmedProperties`: Asserts valid mapping.
    - `Create_WhenAvatarIsWhitespaceOrEmpty_NormalizesAvatarUrlToNull`: Asserts null normalization.
    - `Create_WhenNameExceedsMaxLength_ReturnsInvalidGuestNameError`: Asserts boundary constraint (> 150 chars).
  - `tests/cafedebug.backend.api.test/Application/Podcasts/Domain/EpisodeTests.cs`:
    - `SetDuration_WhenDurationIsZeroOrNegative_ThrowsArgumentOutOfRangeException`: Asserts duration invariant.
    - `SetSlug_WhenValidSlugProvided_SetsSlugAndUpdatesTimestamp`: Asserts timestamp update.

---

### Task 2: Persistence Configuration and MySQL Rollout

**Goal:** Configure database schema mappings, indexes, and owned entities in MySQL via EF Core to optimize query execution and enforce uniqueness.

#### Implementation Details
1. Update `EpisodeModelBuilder.cs` in `src/cafedebug-backend.infrastructure/Data/ConfigurationModelBuilder/`:
   - Map `Slug`: `varchar(150)`, `IsRequired()`, unique index `IX_Episode_Slug`.
   - Map `AudioUrl`: `varchar(2000)`, `IsRequired()`.
   - Map `DurationSeconds`: `int`, `IsRequired()`.
   - Map `Guest` as an owned entity (`OwnsOne(e => e.Guest)`) with columns `GuestName` (`varchar(150)`) and `GuestAvatarUrl` (`varchar(2000)`).
   - Configure composite index `IX_Episode_Status_PublishedAt_Number` on `(Status, PublishedAt, Number)` for high-throughput public listing.
2. Update `CategoryModelBuilder.cs` in `src/cafedebug-backend.infrastructure/Data/ConfigurationModelBuilder/`:
   - Map `Key`: `varchar(50)`, `IsRequired()`, unique index `IX_Category_Key`.
3. Apply reviewed, versioned SQL separately from application deployment. For the guest release follow the [catalog rollout](../../../DEPLOYMENT.md#public-episode-catalog-schema-rollout) and the guarded devstack `migrations/production/README.md`.
   - Rehearse the full guarded sequence through guest verification on a restored copy, including when media is complete.
   - Require both playback fields on creation. Existing episodes may have gaps. Defer NOT NULL enforcement until a later window with every URL and duration verified.
   - Preserve existing search indexes. Stop if an ALTER cannot run within the approved availability budget.

#### Test Review & Validation
- **Verification Criteria:**
  - Build and verify the EF Core mappings against the migrated MySQL schema.
  - Inspect the versioned SQL and the resulting index definitions (`IX_Episode_Slug`, `IX_Category_Key`, `IX_Episode_Status_PublishedAt_Number`).
  - Confirm column types, nullability, and the enforced positive-duration check.

---

### Task 3: Generic HybridCache Infrastructure Abstraction

**Goal:** Provide an extensible, generic caching layer backed by .NET 10 `HybridCache` to protect against cache stampedes, manage L1/L2 memory tiers, and isolate the Application layer from infrastructure dependencies.

#### Implementation Details
1. Add `Microsoft.Extensions.Caching.Hybrid` package dependency:
   - Add package version in `Directory.Packages.props`.
   - Reference `Microsoft.Extensions.Caching.Hybrid` in `src/cafedebug-backend.infrastructure/cafedebug-backend.infrastructure.csproj`.
2. Define `ICacheService` interface in `src/cafedebug.backend.application/Common/Interfaces/ICacheService.cs`:
   - `GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? expiration, IReadOnlyCollection<string>? tags, CancellationToken cancellationToken)`.
   - `GetAsync<T>(string key, CancellationToken cancellationToken)`.
   - `SetAsync<T>(string key, T value, TimeSpan? expiration, IReadOnlyCollection<string>? tags, CancellationToken cancellationToken)`.
   - `RemoveAsync(string key, CancellationToken cancellationToken)`.
   - `RemoveByTagAsync(string tag, CancellationToken cancellationToken)`.
3. Implement `HybridCacheService` in `src/cafedebug-backend.infrastructure/Caching/HybridCacheService.cs`:
   - Inject `HybridCache` and `ILogger<HybridCacheService>`.
   - Implement `GetOrCreateAsync`, `SetAsync`, `RemoveAsync`, and `RemoveByTagAsync`.
   - Implement stampede-protected retrieval with configurable default expiration (10 minutes).
4. Register HybridCache in `src/cafedebug-backend.infrastructure/Common/Extensions/ServiceCollectionExtensions.cs` and `Program.cs`:
   - `services.AddHybridCache()`.
   - `services.AddSingleton<ICacheService, HybridCacheService>()`.

#### Test Review & Validation
- **Unit Tests to Create:**
  - `tests/cafedebug.backend.api.test/Infrastructure/Caching/HybridCacheServiceTests.cs`:
    - `GetOrCreateAsync_WhenKeyNotPresent_ExecutesFactoryAndReturnsValue`: Asserts factory execution on cache miss.
    - `GetOrCreateAsync_WhenKeyExists_ReturnsCachedValueWithoutExecutingFactory`: Asserts L1/L2 cache hit behavior.
    - `RemoveByTagAsync_WhenCalled_DelegatesTagEvictionToHybridCache`: Asserts tag-based invalidation.
    - `GetOrCreateAsync_WhenCancellationTokenTriggered_PropagatesCancellation`: Asserts cancellation propagation.

---

### Task 4: Public Episode Contracts, Validation Guardrails & Query Engine

**Goal:** Define strict DTO contracts, enforce request parameter guardrails via FluentValidation, and implement high-efficiency MySQL queries with accent-insensitive multi-column search.

#### Implementation Details
1. Create Request & Response DTO records:
   - `src/cafedebug.backend.application/Podcasts/DTOs/Requests/PublicEpisodePageRequest.cs`:
     - Properties: `Search`, `Category`, `Page` (default 1), `PageSize` (default 6), `SortBy` (default `"publishedAt"`), `Descending` (default `true`).
   - `src/cafedebug.backend.application/Podcasts/DTOs/Responses/PublicEpisodeListResponse.cs`:
     - `Items` (`IReadOnlyList<PublicEpisodeItemResponse>`), `Page`, `PageSize`, `PageCount`, `TotalCount`.
   - `src/cafedebug.backend.application/Podcasts/DTOs/Responses/PublicEpisodeItemResponse.cs`:
     - `Slug`, `Number`, `Title`, `ShortDescription`, `PublishedAt` (ISO 8601 string), `DurationSeconds`, `AudioUrl`, `ImageUrl`, `Category` (`PublicCategoryResponse`), `Guest` (`PublicGuestResponse?`).
   - `PublicCategoryResponse(string Key, string Name)`.
   - `PublicGuestResponse(string Name, string? AvatarUrl)`.
2. Create `PublicEpisodePageRequestValidator` in `src/cafedebug.backend.application/Podcasts/Validators/Episodes/PublicEpisodePageRequestValidator.cs`:
   - `Page >= 1`.
   - `1 <= PageSize <= 50`.
   - `SortBy` whitelisted to `["publishedat", "number", "title"]`.
   - `Category` max length 50 with regex `^[a-z0-9-]+$`.
   - `Search` max length 100.
3. Update `IEpisodeRepository` in `src/cafedebug-backend.domain/Podcasts/Repositories/IEpisodeRepository.cs`:
   - `Task<(IReadOnlyList<Episode> Items, int TotalCount)> GetPublicEpisodesAsync(PublicEpisodePageRequest request, CancellationToken cancellationToken = default);`
   - `Task<Episode?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);`
4. Implement query methods in `EpisodeRepository.cs`:
   - Filter published or scheduled status with `PublishedAt` at or before the current UTC time.
   - Filter `Category.Key == request.Category.ToLowerInvariant()` when category is provided.
   - Multi-column `EF.Functions.Like` over `Title`, `ShortDescription`, `Guest.Name`, and `Category.Name` leveraging MySQL `utf8mb4_0900_ai_ci` collation.
   - Deterministic sorting by `PublishedAt DESC, Number DESC` or requested sort column with `Number DESC` tie-breaker.
   - Page-1 count optimization: if `Page == 1` and `Items.Count < PageSize`, set `TotalCount = Items.Count` without issuing an extra SQL `COUNT(*)` query.

#### Test Review & Validation
- **Unit Tests to Create:**
  - `tests/cafedebug.backend.api.test/Application/Podcasts/Validators/PublicEpisodePageRequestValidatorTests.cs`:
    - `Validate_WhenValidParameters_PassesValidation`: Asserts valid defaults.
    - `Validate_WhenPageIsZeroOrNegative_FailsWithDescriptiveMessage`: Asserts page guardrails.
    - `Validate_WhenPageSizeExceedsMaximum_FailsWithDescriptiveMessage`: Asserts pageSize <= 50.
    - `Validate_WhenSortByIsUnwhitelisted_FailsWithAllowedValuesList`: Asserts sort column whitelist.
    - `Validate_WhenCategoryContainsInvalidChars_FailsValidation`: Asserts category regex.

---

### Task 5: Application Service Public Operations & Cache Orchestration

**Goal:** Implement business logic coordination in `EpisodeService`, caching public queries under the `"episodes"` tag and ensuring automatic tag invalidation across all mutation operations (`Create`, `Update`, `Delete`).

#### Implementation Details
1. Update `IEpisodeService` interface in `src/cafedebug.backend.application/Podcasts/Interfaces/Episodes/IEpisodeService.cs`:
   - `Task<Result<PublicEpisodeListResponse>> GetPublicEpisodesAsync(PublicEpisodePageRequest request, CancellationToken cancellationToken = default);`
   - `Task<Result<PublicEpisodeItemResponse>> GetPublicEpisodeBySlugAsync(string slug, CancellationToken cancellationToken = default);`
2. Update `EpisodeService.cs`:
   - Inject `ICacheService`.
   - In `GetPublicEpisodesAsync`:
     - Construct cache key: `$"public_episodes_{request.Category}_{request.Search}_{request.Page}_{request.PageSize}_{request.SortBy}_{request.Descending}"`.
     - Use `_cacheService.GetOrCreateAsync` with tags `["episodes"]` and 10-minute expiration.
     - Map entities to `PublicEpisodeListResponse` with calculated `PageCount` (`Math.Ceiling(totalCount / (double)pageSize)`).
   - In `GetPublicEpisodeBySlugAsync`:
     - Construct cache key: `$"public_episode_slug_{slug.ToLowerInvariant()}"`.
     - Use `_cacheService.GetOrCreateAsync` with tags `["episodes"]`.
     - If episode not found or not published, return failure `EpisodeError.NotFoundBySlug`.
   - In `CreateAsync`, `UpdateAsync`, and `DeleteAsync`:
     - Invalidate cache tag: `await _cacheService.RemoveByTagAsync("episodes", cancellationToken)`.

#### Test Review & Validation
- **Unit Tests to Update / Add in `tests/cafedebug.backend.api.test/Application/Podcasts/Services/EpisodeServiceTest.cs`:**
  - `GetPublicEpisodesAsync_WhenCached_ReturnsCachedResponseWithoutCallingRepository`: Asserts cache retrieval.
  - `GetPublicEpisodesAsync_WhenNotCached_QueriesRepositoryAndSetsCache`: Asserts repository call and cache storage.
  - `GetPublicEpisodesAsync_WhenDraftEpisodesExist_ExcludesFromReturnedItems`: Asserts draft exclusion.
  - `GetPublicEpisodesAsync_WhenScheduledForFuture_ExcludesFromReturnedItems`: Asserts future episode exclusion.
  - `GetPublicEpisodeBySlugAsync_WhenSlugExistsAndPublished_ReturnsMappedDto`: Asserts slug retrieval.
  - `GetPublicEpisodeBySlugAsync_WhenSlugDoesNotExist_ReturnsNotFoundError`: Asserts not found handling.
  - `CreateAsync_WhenEpisodeSuccessfullyCreated_EvictsEpisodesCacheTag`: Asserts cache tag eviction on create.
  - `UpdateAsync_WhenEpisodeSuccessfullyUpdated_EvictsEpisodesCacheTag`: Asserts cache tag eviction on update.
  - `DeleteAsync_WhenEpisodeSuccessfullyDeleted_EvictsEpisodesCacheTag`: Asserts cache tag eviction on delete.

---

### Task 6: Public API Controller, SEO Canonical Redirects & HTTP Caching

**Goal:** Expose public REST endpoints with OpenAPI annotations, XML documentation, HTTP cache headers, and automatic permanent `301 Moved Permanently` redirects for legacy integer IDs.

#### Implementation Details
1. Update `EpisodesController` in `src/cafedebug-backend.api/Controllers/Public/EpisodesController.cs`:
   - Attribute routing: `[Route("api/v1/public/episodes")]`, `[Tags("Public - Episodes")]`.
   - `[HttpGet]` action `GetPublicList([FromQuery] PublicEpisodePageRequest request, CancellationToken cancellationToken)`:
     - Sets header `Cache-Control: public, max-age=120, stale-while-revalidate=60`.
     - Calls `_episodeService.GetPublicEpisodesAsync`.
     - Returns `200 OK` with `PublicEpisodeListResponse` or `400 BadRequest`.
   - `[HttpGet("{identifier}")]` action `GetByIdentifier(string identifier, CancellationToken cancellationToken)`:
     - If `int.TryParse(identifier, out var id)` succeeds:
       - Calls the public-only numeric lookup `_episodeService.GetPublicEpisodeSlugByIdAsync(id, cancellationToken)`.
       - If a published episode has a valid slug, returns a permanent redirect to that slug.
       - If not found, returns `404 NotFound`.
     - Else:
       - Sets header `Cache-Control: public, max-age=300, stale-while-revalidate=120` for a successful slug response.
       - Calls `_episodeService.GetPublicEpisodeBySlugAsync(identifier)`.
       - If found, returns `200 OK` with `PublicEpisodeItemResponse`.
       - If not found, returns `404 NotFound`.
   - Add full XML documentation comments for all actions, parameters, and HTTP response codes.

#### Test Review & Validation
- **Unit Tests to Create / Update:**
  - `tests/cafedebug.backend.api.test/Presentation/Public/EpisodesControllerTests.cs`:
    - `GetAll_WhenValidRequest_ReturnsOkWithPublicEpisodeListResponseAndCacheHeader`: Asserts 200 OK + Cache-Control header.
    - `GetByIdentifier_WhenNumericIdPassed_Returns301RedirectWithCanonicalSlugUrl`: Asserts HTTP 301 Moved Permanently.
    - `GetByIdentifier_WhenValidSlugPassed_ReturnsOkWithEpisodeDetails`: Asserts HTTP 200 OK.
    - `GetByIdentifier_WhenSlugNotFound_ReturnsNotFound`: Asserts HTTP 404.

---

### Task 7: Test Suite Review, Regression Validation & Build Verification

**Goal:** Ensure complete build integrity, zero compiler warnings, 100% test pass rate, and verifiable adherence to Clean Architecture and .NET 10 best practices.

#### Implementation & Verification Steps
1. Execute full solution build:
   ```bash
   dotnet build cafedebug-backend.api.sln --configuration Release
   ```
   - Verify 0 compilation errors and 0 warnings.
2. Execute full automated test suite:
   ```bash
   dotnet test cafedebug-backend.api.sln --configuration Release
   ```
   - Verify 100% test pass rate across all unit, domain, validation, and service test suites.
3. Review code against project architectural standards:
   - Clean Architecture boundary check (`API -> Application -> Domain`, `Infrastructure -> Domain/Application interfaces`).
   - C# 12+ / .NET 10 idiomatic constructs (primary constructors, record types, immutable value objects, `CancellationToken` flow).
