# Multiple guests per episode — implementation tickets

**Review status** — Approved. All 16 tickets and their dependencies are agreed. The [final specification](./spec.md) defines the requirements. See the [glossary](../../../GLOSSARY.md), [shared profiles](../../../docs/adr/0001-shared-guest-profiles.md) and [catalog cutover](../../../docs/adr/0002-guest-catalog-cutover.md).

**Release status** — All 16 tickets are complete. [Deployment remains NO-GO](./verification.md#remaining-release-gates). The local rehearsal used fixture media and two synthetic episodes on a restored development catalog.

## Delivery order

Tickets **01, 02, 03 and 13** have no blockers. A ticket can start when its direct blockers are complete. Parallel work can use fixtures for behavior supplied by a sibling ticket. Ticket 15 verifies the combined behavior. These pre-release slices must ship together.

| Ticket | Blocked by | What it delivers |
| --- | --- | --- |
| [01 · Protect unpublished episode credits](#01-protect-unpublished-episode-credits) | None | Keep admin episode data private while public episodes remain accessible. |
| [02 · Reject stale episode saves and deletes](#02-reject-stale-episode-saves-and-deletes) | None | Stop an old editor form from undoing a more recent editorial change. |
| [03 · Save a reusable guest profile](#03-save-a-reusable-guest-profile) | None | Create and retrieve an independent guest, even before the first appearance. |
| [04 · Confirm possible namesakes](#04-confirm-possible-namesakes) | 03 | Let editors review matching people before creating a distinct profile. |
| [05 · Find a guest for an episode](#05-find-a-guest-for-an-episode) | 03 | Search active or retired profiles and distinguish namesakes across pages. |
| [06 · Correct a shared profile safely](#06-correct-a-shared-profile-safely) | 04 | Patch selected fields, detect new matches and protect concurrent edits. |
| [07 · Save an ordered panel atomically](#07-save-an-ordered-panel-atomically) | 01, 02, 03 | Assign, reorder and clear credits with the episode and preserve the old state on failure. |
| [08 · Show every guest on public episodes](#08-show-every-guest-on-public-episodes) | 07 | Display complete panels on public lists and details while protecting private credits. |
| [09 · Retire and reactivate a guest](#09-retire-and-reactivate-a-guest) | 04, 07 | Preserve existing credits and prevent new assignments during retirement. |
| [10 · Reconcile and remove duplicate profiles](#10-reconcile-and-remove-duplicate-profiles) | 04, 07 | Find affected episodes, correct each credit and delete only an unused profile. |
| [11 · Discover episodes by guest](#11-discover-episodes-by-guest) | 08 | Combine guest identity, text and category filters without losing co-guests or duplicating results. |
| [12 · Refresh lists at scheduled publication](#12-refresh-lists-at-scheduled-publication) | 08 | Make a previously empty list expire when the next known episode becomes public. |
| [13 · Review historical credits](#13-review-historical-credits) | None | Turn legacy credits and approved descriptions into a repeatable editorial mapping. |
| [14 · Rehearse the catalog conversion on fixtures](#14-rehearse-the-catalog-conversion-on-fixtures) | 07, 13 | Prove synthetic legacy and fresh catalogs converge and block unsafe column removal. |
| [15 · Verify the pre-release v1 contract](#15-verify-the-pre-release-v1-contract) | 05, 06, 09, 10, 11, 12 | Verify the completed API, MySQL behavior and both client journeys on a release candidate. |
| [16 · Rehearse cutover and recovery](#16-rehearse-cutover-and-recovery) | 14, 15 | Prove a restored catalog can switch schemas and recover without losing new panel edits. |

## Completion rules

- Deliver each behavior through the relevant domain, application, persistence and HTTP boundaries. Keep controllers thin and EF Core in Infrastructure. Use the existing result filters, validators, mappings and test stack. Add OpenAPI changes with each affected operation.
- Protect every new admin operation with existing authentication. Return no-store responses, preserve the public visibility rules and verify failures through actual HTTP binding and filters with mocked services.
- Keep regular Release CI independent of an external database. Use isolated EF Core InMemory stores where needed, real HybridCache and a controlled clock. Include focused automated tests with every slice.
- Write MySQL-specific checks alongside each affected behavior. Run them separately before deployment with the target engine, SQL mode and collation. Use current reads after locking, the configured transaction retry strategy and fresh checks after rollback. Verify an uncertain commit before replaying a write.
- Invalidate the shared episodes tag after committed profile, lifecycle or credit changes. Skip rejected, rolled-back and unchanged operations. Never treat an incomplete ticket sequence as a deployable v1 contract.
- The backend owns the API. The companion devstack owns MySQL scripts. Frontend work, automatic merging, profile scraping, public guest directories and production execution are outside this breakdown.

**Coverage key** — Story numbers refer to the [user stories](./spec.md#user-stories). Scenario numbers count from 1 within each [acceptance table](./spec.md#acceptance-criteria) in specification order. W = profile and episode workflows, A = admin contracts, I = identity and lifecycle, P = public discovery, D = persistence and concurrency, C = cache and query behavior, M = migration and recovery. A repeated reference indicates a cross-ticket check.

## Tickets

### 01 Protect unpublished episode credits

**What to build** — Keep admin episode data private while public episodes remain accessible.

**Blocked by** — None

**Status** — complete

**Coverage** — Stories 14 · A1 C5

- [x] Require the existing admin authorization on episode list and detail as well as writes. Return 401 for missing or invalid credentials and 403 when authenticated access is forbidden.
- [x] Request a draft and a scheduled interview anonymously through the actual HTTP routes. Neither response reveals the guests. Authenticated reads see current database values with `Cache-Control: no-store` even when public entries are stale.
- [x] Verify the same public visibility and caching rules for anonymous and signed-in listeners. Apply the admin boundary to each guest endpoint as it lands.

### 02 Reject stale episode saves and deletes

**What to build** — Stop an old editor form from undoing a more recent editorial change.

**Blocked by** — None

**Status** — complete

**Coverage** — Stories 17 · A9 D1 C4

- [x] Expose an episode `version` starting at 1 on admin reads and successful saves. Include initial values for existing rows in the companion schema change. Require the current value in PUT bodies and DELETE queries.
- [x] One of two edits from the same version wins. The other returns 409 `Episode.VersionConflict` with `currentVersion`. A missing version returns 400. Test stale deletion and successful retry after reloading.
- [x] Advance the version on editorial saves. Preserve concurrent views and likes without treating them as edits. Verify the expected version in the database write condition using two independent sessions.
- [x] Keep successful episode creation, slug generation, audio metadata, UTC conversion and cache invalidation working. Establish the conflict response through the existing result filter.
- [x] Make post-commit invalidation safe for reuse by guest writes. Retry eviction briefly, log and monitor failures, and preserve a successful save. Never replay the write to repair the cache. Test a forced eviction failure and a rolled-back edit.

**Verification** — CI covers independent EF Core InMemory sessions, aborted saves and the SQL generated by the MySQL provider. Disposable MySQL subsequently verified competing panel replacements, rollback and stale deletion. See the [verification record](./verification.md) and the companion migration 002 runbook.

### 03 Save a reusable guest profile

**What to build** — Create and retrieve an independent guest, even before the first appearance.

**Blocked by** — None

**Status** — complete

**Coverage** — Stories 9 · I4 I5 I10

- [x] An authenticated editor can POST a name-only or complete guest and GET the saved profile by positive ID. Return 201 then 200, active status, version 1 and nulls for missing optional fields. Unknown IDs return 404.
- [x] Persist Guest independently of Episode and TeamMember, with its own MySQL table and matching EF mapping. Team membership changes leave the profile untouched. No public directory or independent public profile is introduced.
- [x] Check every trimmed limit at the boundary and one character over. Accept HTTPS GitHub accounts and LinkedIn personal profiles. Reject repositories, posts and unrelated hosts. Accept direct HTTP(S) images and existing uploads, including extensionless photos with query parameters.
- [x] Exercise authentication, no-store responses and the field-error envelope. Prove the saved profile survives a reload without an episode. Keep this path pre-release until duplicate review is in place.

### 04 Confirm possible namesakes

**What to build** — Let editors review matching people before creating a distinct profile.

**Blocked by** — 03

**Status** — complete

**Coverage** — Stories 10, 21 · I1 I9 D8

- [x] On creation, compare names ignoring case, accents and extra spaces and compare normalized nonempty social profile URLs. Include retired and active people. Never match two absent URLs or merge automatically.
- [x] Return 409 `Guest.DuplicateConfirmationRequired` with complete `candidates`. Permit reuse or creation of a namesake after explicit confirmation of the exact current ID set, regardless of order.
- [x] Recompute under one short database lock shared by all instances. Release it before requesting review. A changed set, including an empty set, requires fresh review. No partial profile is saved.
- [x] Coordinate two independent MySQL sessions creating the same previously unseen guest. One commits and the other sees that profile in the conflict. Repeat with a third candidate added between review and retry.

**Evidence** — `scripts/test-episode-guests-mysql.sh` reproduced two successful inserts before the lock. On disposable MySQL 8.0.46 with InnoDB and `utf8mb4_0900_ai_ci`, two independent services then produced one save and one review conflict. Adding a candidate invalidated the earlier confirmation.

### 05 Find a guest for an episode

**What to build** — Search active or retired profiles and distinguish namesakes across pages.

**Blocked by** — 03

**Status** — complete

**Coverage** — Stories 3, 10 · A3

- [x] GET the protected guest list as the standard admin page of complete profiles. Support case- and accent-insensitive name search, active by default and explicit retired or all status filters.
- [x] Verify defaults of page 1, ten items and name ascending with ID tie-breaks. Check descending order, identical names across pages, empty results and 400 for invalid filters, sorting or bounds outside the contract.
- [x] Use active, unassigned and retired fixtures. Show current status and version without reading stale public cache data. Browsing filters never restrict duplicate review.

### 06 Correct a shared profile safely

**What to build** — Patch selected fields, detect new matches and protect concurrent edits.

**Blocked by** — 04

**Status** — complete

**Coverage** — Stories 4, 22 · A10 I2 I3 I6 I7

- [x] PATCH with the current guest version. Preserve omitted values, clear optional fields with null or blank, reject an empty name, and leave retirement status alone. Return 200 and the resulting profile. Test concurrent writes and 409 `Guest.VersionConflict`.
- [x] Only newly matching identities trigger the confirmation protocol. Exclude self and existing matches. Recheck before commit and preserve the original on rejection. A biography edit needs no namesake review.
- [x] Correct a retired profile without reactivation. Keep social links independent of photo URLs and preserve image query strings. Changing or clearing a photo never imports or deletes a file.
- [x] Invalidate the episodes tag only after commit. Handle an eviction failure separately from the saved profile. A successful correction changes one guest version without rewriting episode rows. Verify the effect on real panels in ticket 15.

### 07 Save an ordered panel atomically

**What to build** — Assign, reorder and clear credits with the episode and preserve the old state on failure.

**Blocked by** — 01, 02, 03

**Status** — complete

**Coverage** — Stories 1, 2, 3, 5, 11, 16, 17 · W1 W2 W5 W6 A5 A7 A8 D4 D5 D6

- [x] Through admin POST, PUT, list and detail, save and reload zero, one or several ordered guests. Use `guestIds` for input and the approved `guests` summaries for output. Reject any legacy `guest` field, including null or mixed input, with actionable 400 errors.
- [x] Omitted or null IDs mean no guests on create and preserve the list on update. An empty array clears it. A populated array replaces it. Keep the first entry ordinary. Verify a cancelled or failed episode save leaves an independently saved guest intact.
- [x] Validate membership against current locked rows in stable ID order. Keep each guest unique. Report missing, repeated and newly assigned retired IDs together under zero-based field keys in one 400. Test with a retired fixture before lifecycle actions land.
- [x] Persist episode-owned appearances using the specified composite key, unique order, reverse index and signedness-compatible foreign keys. Verify effective cascade from Episode and restrict from Guest despite the context-wide delete override.
- [x] Commit metadata, episode version and list replacement together. Swap positions safely. Force failure between removal and reinsertion and verify complete rollback. Reject stale reorders and deletes. A successful episode deletion preserves all guest profiles.
- [x] Complete this slice against the expanded schema. Keep the legacy columns available to remaining readers until the rehearsed cutover. Never dual-write a panel to the singular fields.

### 08 Show every guest on public episodes

**What to build** — Display complete panels on public lists and details while protecting private credits.

**Blocked by** — 07

**Status** — complete

**Coverage** — Stories 1, 2, 4, 6, 14 · P2 P3 P9 D3 C6 C7

- [x] Serve ordered `guests` on both public v1 routes, including empty arrays. List entries contain ID, name and photo. Detail adds the five remaining profile fields. Remove `guest` and exclude all admin-only information.
- [x] Page visible episodes first, then load ordered credits in one batch, skipping it for an empty page. Use one consistent snapshot and UTC cutoff for counts, page and credits, including split detail reads. Force an archive and credit change between queries and check that private credits never leak.
- [x] Move the existing guest-name search off the legacy columns as the mapping changes. Preserve title, short description and category matching, canonical redirects, 404s, sorting and ordinary headers. Eliminate remaining runtime dependencies on the old columns before removal.
- [x] Isolate the new response shape in cache keys. Verify cold pages of one and fifty episodes need one guest batch each, with a count only when necessary. Warm list and slug hits avoid repeat reads.

### 09 Retire and reactivate a guest

**What to build** — Preserve existing credits and prevent new assignments during retirement.

**Blocked by** — 04, 07

**Status** — complete

**Coverage** — Stories 12, 15 · W3 W4 A2 I11 D7

- [x] PATCH the status endpoint with `isRetired` and the guest version. Return 200 with the resulting profile. Check the version before an unchanged request, which must leave timestamps, version and cache intact. Reject stale requests with 409.
- [x] Keep a retired match visible during duplicate review. Reusing it for new work requires explicit reactivation. Selecting a name or editing a profile cannot reactivate it.
- [x] Retire Ana after scheduling a panel. Keep, reorder or remove her existing credit. Publication remains valid, but a saved removal prevents reassignment until reactivation. Invalidate after actual changes only.
- [x] Exercise both commit orders with separate MySQL sessions. An earlier assignment survives retirement. Earlier retirement blocks the new assignment and rolls back the whole episode edit. Verify public search and profile editing after integration in ticket 15.

### 10 Reconcile and remove duplicate profiles

**What to build** — Find affected episodes, correct each credit and delete only an unused profile.

**Blocked by** — 04, 07

**Status** — complete

**Coverage** — Stories 5, 13, 18 · A4 I8 I12 D2

- [x] Filter admin episodes by positive `guestId` across every publication state, including the existing text search path. Filter before counting and paging, keep full ordered summaries and return an empty page for an unknown positive ID.
- [x] Manually correct a duplicate already credited beside the retained guest. Preserve other positions relative to one another. Any remaining credit, including a draft or archived appearance, prevents deletion with 409 `Guest.HasAppearances` and `appearanceCount`.
- [x] DELETE requires the current guest version. Reject stale deletes, check credit count again under the appropriate locks and remove an unused guest with 204. Never delete a profile automatically after its last credit.
- [x] Test assignment versus deletion in both commit orders on MySQL. No outcome leaves a dangling appearance, a partial edit or an unreviewed duplicate. Update duplicate candidates when an identity disappears.

### 11 Discover episodes by guest

**What to build** — Combine guest identity, text and category filters without losing co-guests or duplicating results.

**Blocked by** — 08

**Status** — complete

**Coverage** — Stories 7, 8, 19, 20 · P4 P5 P6 P7 P8 C2

- [x] Filter the public v1 list by positive `guestId` alongside category and text. Return 400 for malformed or nonpositive values and identical empty 200 pages for unknown and nonpublic identities.
- [x] Search all current guest names and the existing episode fields. Preserve literal wildcard handling and accent insensitivity. Ignore other guest fields. Verify Ana's filter plus Bruno's name returns their shared panel once and in full.
- [x] Filter before sorting, paging and counting. Confirm two matching names on one episode count once, while two namesakes remain distinguishable by ID. Preserve the approved deterministic sort.
- [x] Separate filtered and unfiltered cache keys across all query dimensions. Verify isolated hits and correct results after invalidation. Exercise the MySQL collation directly and check old and new name searches after the integrated rename in ticket 15.

### 12 Refresh lists at scheduled publication

**What to build** — Make a previously empty list expire when the next known episode becomes public.

**Blocked by** — 08

**Status** — complete

**Coverage** — Stories 7, 14 · P1 C3

- [x] Include the earliest future published or scheduled UTC release in the same snapshot as the page. Determine it across the whole catalog and keep it internal. Exclude drafts and archived episodes.
- [x] Cap application expiry and combined HTTP fresh and stale reuse at that deadline for all lists, including empty pages. On hits recompute remaining seconds. Trim stale reuse first. Discard a page that crosses the deadline while loading.
- [x] Warm a page before a noon release. At 11:59:50 allow at most ten seconds of HTTP reuse. At noon the episode becomes discoverable. Verify schedule changes, archival and ordinary cache defaults with a controlled clock. Repeat on a filtered page in ticket 15.

### 13 Review historical credits

**What to build** — Turn legacy credits and approved descriptions into a repeatable editorial mapping.

**Blocked by** — None

**Status** — complete

**Coverage** — Stories 2, 3, 10, 14 · M3 M4

- [x] Using synthetic or approved exports, produce a reviewable inventory and mapping from episode ID to stable guest references and editorial order. Record unresolved structured credits, source values, evidence and approved exclusions in protected artifacts.
- [x] Include the episode 14 case with three guests, a host and an interviewer. Leave source descriptions intact. A missing structured credit means unknown participation. Separate deferred description reviews from blocking structured discrepancies.
- [x] Require explicit review for namesakes, repeated people, compound names, blank names and orphaned photos. Never infer identity or roles automatically. Preserve conflicting photos for review and allow an approved identity without a photo.
- [x] Demonstrate a report that blocks unexplained structured records, accepts documented exclusions, and allows deferred description enrichment. Keep private source data out of version control.

### 14 Rehearse the catalog conversion on fixtures

**What to build** — Prove synthetic legacy and fresh catalogs converge and block unsafe column removal.

**Blocked by** — 07, 13

**Status** — complete

**Coverage** — Stories 2, 3, 11 · M1 M2 M3 M4

- [x] Prepare separately reviewable companion MySQL steps for expansion, mapping, verification and column removal. Align fresh schema and seeds with the final constraints. Use synthetic fixtures only for this ticket.
- [x] Backfill approved profiles and ordered appearances twice before removal. Demonstrate stable generated identities, initial versions, exact credit order, no duplicates or orphans and preservation of unrelated metadata.
- [x] Compare fresh and migrated schemas. Inject unresolved structured records, conflicting photos, drift and missing backup evidence. Stop destructive steps on failed checks. Permit deferred description reviews and approved identities without a verified photo.
- [x] Prove both old columns can be dropped in the same simulated cutover after checks and legacy reader shutdown. Report FULLTEXT preservation and lock behavior. The release rehearsal with actual consumers belongs to ticket 16.

### 15 Verify the pre-release v1 contract

**What to build** — Verify the completed API, MySQL behavior and both client journeys on a release candidate.

**Blocked by** — 05, 06, 09, 10, 11, 12

**Status** — complete

**Coverage** — Stories 4, 6, 7, 12, 15, 18, 21, 22 · A6 A10 C1 C2 C4

- [x] Verify the Release build and the regular in-memory suite. Compare OpenAPI with actual public and authenticated admin HTTP contracts, including indexed 400 errors, all four 409 codes and their contexts. Confirm that stale profile changes never advance episode versions.
- [x] Verify real services and repositories on disposable MySQL independently of the mocked HTTP suite. Collect the earlier tickets' query, transaction, concurrent session and failure evidence for this revision. Report query counts and timings without a new latency threshold.
- [x] Warm two appearances, old and new name searches, filtered and empty pages and a slug. Rename Ana. Verify both refreshed appearances, namesake isolation and unchanged co-guests. Confirm existing retired credits remain searchable and scheduled filtered pages expire on time.
- [x] Force a post-commit eviction failure. Confirm success, bounded retries, observable failure and one database write. Preserve episode and category invalidation. Do not claim immediate refresh on other instances or in browsers.
- [x] Record backend acceptance separately from deployment approval. Run a manual smoke test against compatible public and admin clients for zero, one and multiple guests, ordering, shared corrections, removal, retirement, duplicate review and stale saves. Missing client or MySQL evidence blocks deployment.

### 16 Rehearse cutover and recovery

**What to build** — Prove a restored catalog can switch schemas and recover without losing new panel edits.

**Blocked by** — 14, 15

**Status** — complete on a [disposable restored development catalog](./verification.md#ticket-16-restored-catalog-rehearsal)

**Coverage** — Stories 2, 4, 5, 11 · M5

- [x] On a restored copy, document the tested revision, backup restoration, write pause, refreshed inventory and mapping, validation results, reader drain and measured lock duration. Stop if any required evidence is missing.
- [x] Rehearse the same-cutover column drop, compatible API and client switch, removal of incompatible caches and smoke checks before reopening test writes. Verify both old columns are absent.
- [x] Save a new panel, simulate recovery and preserve the post-backup changes before restoration. Demonstrate reconciliation without reducing the panel to one credit. Serve only compatible application and schema pairs.
- [x] Produce a go/no-go record linking the test, consumer, mapping and recovery evidence. Leave actual deployment and production database changes outside this plan.
