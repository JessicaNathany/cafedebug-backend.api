# Public Episode List API Contract & Slug Resolution

## Status

Approved for implementation.

## Goal

Provide a public, high-throughput episode list and slug resolution API (`GET /api/v1/public/episodes` and `GET /api/v1/public/episodes/{identifier}`) for the Café Debug website and web audio player. The system integrates generic .NET 10 `HybridCache` in the infrastructure layer to maximize read throughput, prevent cache stampedes, and deliver sub-millisecond query responses with tag-based invalidation.

## Functional Requirements

- `GET /api/v1/public/episodes`:
  - Accepts `search`, `category`, `page` (default 1), `pageSize` (default 6), `sortBy` (default `publishedAt`), `descending` (default `true`).
  - Strict guardrails: `page >= 1`, `1 <= pageSize <= 50`, `sortBy` whitelisted to `publishedAt`, `number`, `title`. `search` accepts up to 100 characters. `category` accepts up to 50 characters and must match `^[a-z0-9-]+$` when supplied. Invalid values return HTTP `400 Bad Request`.
  - Includes published and scheduled episodes once their UTC publication time arrives. Excludes drafts, archived episodes, and future publication times from items and total count.
  - Multi-column accent-insensitive search over `Title`, `ShortDescription`, `GuestName`, and `CategoryName`.
  - Deterministic ordering with `Number DESC` tie-breaker.
  - Returns `items`, `page`, `pageSize`, `pageCount`, `totalCount`. If no matches exist, returns `items: []`, `pageCount: 0`, `totalCount: 0`.
- `GET /api/v1/public/episodes/{identifier}`:
  - If `{identifier}` is an integer: redirects a published episode with a valid slug to `/api/v1/public/episodes/{slug}` with HTTP `301 Moved Permanently`. Other IDs return HTTP `404 Not Found`.
  - If `{identifier}` is slug: resolves published episode and returns episode details with HTTP `200 OK`, or HTTP `404 Not Found`.
- Caching:
  - Application layer utilizes `ICacheService` abstraction.
  - Infrastructure implements `HybridCacheService` backed by `Microsoft.Extensions.Caching.Hybrid`.
  - Public lists and slug queries cached under tag `"episodes"`.
  - Admin episode writes and category changes that affect episodes evict the `"episodes"` tag.
- HTTP Caching:
  - `GET /api/v1/public/episodes`: `Cache-Control: public, max-age=120, stale-while-revalidate=60`.
  - Successful slug responses send `Cache-Control: public, max-age=300, stale-while-revalidate=120`. Redirects and missing episodes send `Cache-Control: no-store`.

## Admin episode metadata

- Create requires a direct HTTP(S) `audioUrl` and positive whole-second `durationSeconds`. An omitted `slug` is generated from the title and episode number.
- Public lists, public detail and admin reads return JSON null for unavailable `audioUrl` or `durationSeconds` independently. Missing playback fields never change visibility, pagination or credits.
- An update preserves each omitted or null playback field, including an existing unknown value. Supply a valid URL or positive duration independently to fill a gap. The episode page URL is never a playback fallback.
- The catalog interprets publication timestamps as UTC. Offset-bearing timestamps are normalized to UTC on write.

## Acceptance Criteria

- All unit and validation tests pass with 100% success rate.
- `EpisodeSlug` rejects empty, whitespace, uppercase, invalid special characters, and purely numeric strings.
- `GuestInfo` normalizes empty/whitespace avatar strings to `null`.
- Requests with numeric ID receive HTTP `301 Moved Permanently` redirecting to canonical slug URL.
- Draft or future-published episodes are never returned in public query results or counts.
- Mutating an episode via admin service invalidates the `"episodes"` cache tag.
- `dotnet build` and `dotnet test` pass cleanly in Release configuration.
