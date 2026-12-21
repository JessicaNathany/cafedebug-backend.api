# Multiple guests per episode

**Status — Ready for implementation.** This specification defines the pre-release v1 guest contract and the conditions for deployment. It supersedes the single-guest fields, search source, clearing convention and fixed list cache windows in the [public episode specification](../public-episode-api/spec.md). All unrelated catalog behavior remains in force.

## Problem Statement

An editor can currently credit only one guest per episode. The catalog stores a name and an optional avatar on the episode itself. A second appearance by the same person has no reliable connection to the first. Editors have to repeat corrections and listeners cannot distinguish people who share a name.

## Solution

Give each guest one reusable profile. An episode lists zero or more guest appearances. Each appearance connects that episode to a guest. Editing the profile changes the details shown for every appearance, including older episodes.

For example, Ana appears alone on episode 42 and with Bruno on episode 150. When Ana changes companies, both episodes show her new company. Removing Ana from episode 150 leaves Bruno on that episode and preserves Ana's profile and episode 42.

## User Stories

1. As an editor, I want to publish a host-only episode so that I can leave the guest list empty.
2. As an editor, I want to credit everyone on a panel so that each participant is visible individually.
3. As an editor, I want to reuse a returning guest's profile so that all appearances belong to the same person.
4. As an editor, I want to correct a profile once so that older episodes also show the correction.
5. As an editor, I want to remove a mistaken credit from one episode so that other episodes remain accurate.
6. As a listener, I want to see the guests on an episode so that I can identify the participants.
7. As a listener, I want to find episodes with a particular guest so that a name change does not hide earlier appearances.
8. As a listener, I want matching episodes to appear once in search results even when several participants match.
9. As an editor, I want to prepare a guest profile before recording so that I can assign it when the episode is ready.
10. As an editor, I want to review possible matches before creating a profile so that I can distinguish a returning guest from a namesake.
11. As an editor, I want to order a panel's credits so that the list follows the introductions without implying a lead guest.
12. As an editor, I want to retire a guest and later reactivate them so that I can control new assignments without losing past credits.
13. As an editor, I want to delete an unused profile so that I can correct mistakes without disrupting any episode.
14. As an editor, I want the guest list of an unreleased episode to stay private so that preparing an interview does not announce it early.
15. As an editor, I want to see retired guests among possible matches so that I can reactivate a returning guest under their original identity.
16. As an editor, I want to know which assignments prevented a save so that I can correct the list without losing the previous episode details.
17. As an editor, I want a warning when my guest list is out of date so that I can review another editor's changes before replacing it.
18. As an editor, I want to find every episode credited to a duplicate profile so that I can correct the credits individually before deleting the duplicate.
19. As a listener, I want to select a guest on an episode so that I can browse their appearances without mixing up namesakes.
20. As a listener, I want to search within Ana's episodes for Bruno so that I can find panels where they appeared together.
21. As an editor, I want to review new duplicate candidates before confirming a namesake so that I do not overlook a profile another editor just created.
22. As an editor, I want to detect conflicting changes to a shared guest profile so that updating a photo cannot silently undo a colleague's correction across the catalog.

## Domain Model and Invariants

```mermaid
erDiagram
    Episode ||--o{ GuestAppearance : owns
    Guest ||--o{ GuestAppearance : "is credited through"
    Episode {
        int Id PK
        long Version
    }
    GuestAppearance {
        int EpisodeId PK,FK
        int GuestId PK,FK
        int DisplayOrder
    }
    Guest {
        int Id PK
        string Name
        boolean IsRetired
        long Version
    }
```

The diagram shows identity, ordering and lifecycle fields. An episode can exist without guests and a guest can exist without episodes. The same pair occurs at most once.

### Confirmed identity and credit rules

- A guest has one stable identity and one current profile across zero or more episodes. A profile can be created before its first appearance and survives removal of its last credit.
- A nonblank display name is sufficient for public credit. Profile photo URL, job title, company, LinkedIn URL, GitHub URL and short description are optional.
- Guest and team profiles are independent. A team member appears as a guest only when explicitly credited. Joining or leaving the team never changes a guest profile or its credits.
- Different guests may share a display name. During creation, flag a matching name ignoring case, accents and extra spaces, or a matching LinkedIn or GitHub profile URL when supplied. Show possible matches and require the editor to choose an existing profile or explicitly confirm a different person. No match automatically establishes identity.
- An episode owns its guest list. It can be empty. Credit a given guest at most once per episode, even across multiple segments. Preserve editorial order without assigning a lead role.
- Editing a shared profile changes the information shown on every associated episode. Changing one episode's guest list leaves other episodes' credits intact.

### Confirmed lifecycle and visibility rules

- Retirement preserves all existing credits and blocks new assignments until reactivation. Retired guests remain visible and searchable on publicly visible episodes. Editors can correct any profile field without reactivating the guest.
- An editor can keep, reorder or remove an existing retired guest's credit and publish an already credited episode as scheduled. Compare the requested list with the saved guest identities. Once removal is saved, adding the guest back requires explicit reactivation.
- Include retired profiles in duplicate checks. Show their status and offer explicit reactivation of the same profile or confirmation of a different person. Selecting a match alone never reactivates it.
- An editor can permanently delete a profile only when it has no credits across draft, scheduled, published and archived episodes. Removing the last credit never triggers automatic deletion.
- A guest is publicly discoverable only while at least one credited episode is publicly visible. Apply the existing catalog rule to each appearance. Published and scheduled episodes qualify once their UTC publication time arrives. Drafts, archived episodes and future releases never qualify.
- If Ana has one public and one upcoming interview, listeners can discover Ana through the public episode only. Archiving her only public episode ends discovery until another credited episode becomes visible.

### Confirmed editorial workflows

- Save a guest profile independently, then assign the saved guest by ID. Cancelling or failing the episode edit leaves any separately saved profile intact.
- Save episode details and credits atomically. Validate the whole requested list and identify invalid entries, including repeated IDs, unknown IDs and newly assigned retired guests. On failure, create no episode or leave the existing episode unchanged.
- Reject a stale editorial update to an episode or guest. Preserve the latest saved state and require the editor to review it before resubmitting. Never silently combine concurrent lists.
- For a duplicate, choose the profile to keep and find all affected episodes across all publication states. Correct each episode separately, preserving editorial order and keeping only one credit if both profiles appear. Delete the duplicate explicitly only after all its credits are gone.

## Implementation Decisions

### Aggregate boundaries

| Concept | Responsibility |
| --- | --- |
| Guest | Own a stable identity and the current name, photo, job title, company, LinkedIn URL, GitHub URL and short description. |
| Episode | Own its collection of appearances. Allow zero, one or many across publication states. |
| Guest appearance | Refer to a guest by identity within one episode. Carry no copy of the profile. |

Guest and Episode are separate aggregate roots in Podcasts. An editor can prepare a profile before recording. Only an episode can enforce membership and order across its entire panel. The episode and guest identities together identify an appearance, so it needs no independent lifecycle, identifier, controller or repository.

### Layer responsibilities

| Layer | Responsibility |
| --- | --- |
| API | Keep the public and admin episode controllers thin. Add an authenticated admin guest controller. Bind HTTP input, preserve field presence, set cache headers and translate results in the existing filters. Document the new requests, responses and failures in OpenAPI. |
| Application | Use episode and guest services, record DTOs, FluentValidation and explicit mapping extensions. Coordinate guest lookup, editorial decisions and post-commit invalidation. Return `Result` or `Result<T>` through the existing service contracts. |
| Domain | Own guest identity, profile rules, retirement and reactivation. Have Episode validate and replace its ordered appearances as a whole. Keep persistence contracts free of EF Core and HTTP types. |
| Infrastructure | Implement repository contracts, EF Core mappings, MySQL transactions, locks and batched projections. Keep HybridCache behind the existing cache abstraction. |

Use explicit profile changes and episode assignments. A guest correction requires one profile write and cache invalidation, with no fan-out update of episode rows.

### Social profile validation

Accept HTTPS GitHub account links and LinkedIn personal profile links under `/in/`. Reject repository links, posts and unrelated hosts. For duplicate comparison, normalize common host variants and remove trailing slashes, tracking parameters and fragments. Apply these rules to social profile links only. A photo URL is a separate field.

### Profile limits and photo policy

- After trimming, limit the display name to 150 characters, job title to 100, company to 150 and plain-text short description to 1,000. Allow 500 characters per social link and 2,000 for the photo URL.
- Accept absolute HTTP(S) photo URLs from external providers, including direct LinkedIn images, or the existing authenticated image upload endpoint. A file extension is optional. Prefer a guest-approved upload for long-term availability because external links may expire.
- Keep `linkedInUrl` independent of `profilePhotoUrl`. Preserve image query parameters. Never automatically import an image from a social profile or delete the previous image on replacement or removal.

### Read strategy

- On a public list cache miss, apply visibility, category, guest and text filters to the episode query, then sort and page. Load all ordered guest summaries for the returned episode IDs in one batch. Skip that batch for an empty page. Count matching episodes separately when necessary. The number of data queries must stay independent of the number of episodes and guests.
- Use one consistent database snapshot and UTC cutoff for the episode page, count, guest batch and next release. Apply the same consistency rule to detail reads split across queries. This prevents a guest added after archival from leaking into a previously selected public page.
- Keep the application cache abstraction and Infrastructure implementation. Include `guestId` or an unambiguous unfiltered marker in the key alongside normalized category, search, page, page size, sort field and direction. Isolate the new response shape from pre-release entries.
- Admin episode and guest routes always read from the database and return `Cache-Control: no-store`. Public routes apply the same public visibility and caching rules regardless of credentials.

### Cache freshness and invalidation

- Invalidate the shared `episodes` tag after committed guest profile, lifecycle or credit changes. Include list, search, filtered, empty and successful slug entries. Preserve existing episode and category invalidation. Never invalidate for a failed or rolled-back write.
- If invalidation fails after commit, retry briefly with a bounded policy, log and monitor failures, and return the committed result. Never retry the database write to repair the cache. Expiration bounds residual staleness.
- Keep the configured ten-minute application expiration for ordinary reads. Preserve public HTTP defaults of 120 seconds fresh plus 60 seconds of stale reuse for lists, and 300 plus 120 seconds for successful slug details. Redirects and misses remain `no-store`. Ordinary corrections can remain stale at other instances or HTTP caches until expiry.
- For every public list, including empty and filtered pages, cap the application expiration and the **combined** HTTP fresh and stale windows at the next known UTC catalog release. Find the earliest future publication among published or scheduled episodes, independent of filters. Carry this absolute deadline as internal metadata. Recompute remaining whole seconds on each response, including cache hits. Shorten stale reuse first and then freshness. If the deadline passes during loading or before serving a hit, discard the page and reevaluate visibility. Never expose an episode early.
- A schedule created or moved earlier after a response was sent cannot retroactively shorten its HTTP lifetime. Invalidate server entries on schedule edits and apply the new deadline to refreshed responses.

## API Contracts

### Confirmed public v1 contract

The API has not reached production. Replace the singular `guest` property directly in v1 list and detail responses. This approved breaking change supersedes the single-guest representation for public reads. Update contract tests and affected pre-release clients together. No first-guest projection or v2 route is needed.

Both endpoints return `guests` in editorial order, including `[]` when there are no guests. Each entry identifies the same guest across episodes and name changes.

| Endpoint | Fields per guest |
| --- | --- |
| `GET /api/v1/public/episodes` | `id`, `name`, `profilePhotoUrl` |
| `GET /api/v1/public/episodes/{identifier}` on successful detail resolution | All list fields plus `jobTitle`, `company`, `linkedInUrl`, `gitHubUrl`, `shortDescription` |

Keep the [existing public episode contract](../public-episode-api/spec.md) for publication rules, category filtering, pagination, sorting, numeric redirects and slug resolution. The following rules extend the episode list.

- Select a guest by sending their stable ID in the optional `guestId` query parameter. Omission leaves the catalog unfiltered by guest. Malformed or nonpositive IDs return `400`.
- For a valid ID with no visible matches, return `200` with the requested page and page size, `items: []`, `pageCount: 0` and `totalCount: 0`. Unknown identities and guests with only nonpublic credits produce the same response.
- Search the current names of all credited guests alongside the episode title, short description and category name. Preserve case and accent insensitivity and literal wildcard handling. Exclude other profile fields from free-text matching.
- Apply visibility, category, guest and text filters to episodes before pagination. For `guestId=42&search=Bruno`, a panel featuring Ana (42) and Bruno qualifies even when only Bruno's name matches. Count and return each episode once, with its complete ordered list.

### Confirmed admin v1 contract

Require the existing admin authentication on every admin guest and episode operation, including both existing episode GET actions. Only authenticated editors can search profiles, see retired matches and retrieve assignments across all publication states. Public episode reads keep their existing access rules.

#### Guest management

All paths below are relative to `/api/v1/admin`. A complete guest representation contains `id`, `name`, `profilePhotoUrl`, `jobTitle`, `company`, `linkedInUrl`, `gitHubUrl`, `shortDescription`, `isRetired` and the guest's independent `version`. Create a guest with the profile fields and any required duplicate confirmation. New guests start active. The server assigns the ID and initial version. Return absent optional profile values as null.

| Method and path | Success |
| --- | --- |
| `GET /guests` | 200 with the existing admin paged result of complete guest profiles |
| `GET /guests/{id}` | 200 with the complete profile, including retired or unassigned guests |
| `POST /guests` | 201 with the created profile |
| `PATCH /guests/{id}` | 200 with the updated profile |
| `PATCH /guests/{id}/status` | 200 with the resulting profile and version |
| `DELETE /guests/{id}?version=…` | 204 with no body for an unused profile |
| `GET /episodes?guestId=…` | 200 with paginated episodes across all publication states, including drafts and archived episodes |
| `GET /episodes/{id}` | 200 with the current episode, guest summaries and episode version |
| `POST /episodes` | 201 with the created episode |
| `PUT /episodes/{id}` | 200 with the updated episode |
| `DELETE /episodes/{id}?version=…` | 204 with no body after deleting the episode and its credits |

Guest listing supports case- and accent-insensitive name search with `search`. Accept `status=active|retired|all`, defaulting to active. Default to `page=1`, `pageSize=10`, `sortBy=name` and `descending=false`. Support name sorting with ID as a deterministic tie-breaker. Reject unknown status or sort values, a page below 1 or a page size outside 1–100 with 400. The status filter never narrows duplicate review.

Only the status endpoint accepts a lifecycle change. Require an explicit boolean `isRetired` and a current `version`. Check the version first. Requesting the existing status with a current version returns 200 without changing the version, timestamps or caches. A stale version still returns 409.

#### Episode assignments

Apply the optional positive integer `guestId` filter before counting and paging, including on the existing admin search path. Preserve other filters and return the full ordered panel in each matching episode. An unknown positive ID yields an empty page. Preserve existing episode field requirements, slug generation and UTC handling.

Admin episode list, detail, create and update responses return the ordered `guests` array and episode `version`. Each summary includes `id`, `name`, `profilePhotoUrl`, `jobTitle`, `company` and `isRetired`. Fetch the complete guest separately before editing it. Use `[]` for no guests.

Remove the singular `guest` property from responses. Reject its presence on POST or PUT with an actionable `400`, even if null or sent alongside `guestIds`. Explain that editors assign saved IDs and clear credits with `guestIds: []`. This approved pre-release change supersedes the old blank-name clearing convention.

| `guestIds` | POST /api/v1/admin/episodes | PUT /api/v1/admin/episodes/{id} |
| --- | --- | --- |
| Omitted or null | Create without guests | Preserve all existing credits and their order |
| Empty array | Create without guests | Remove all credits from this episode |
| Populated array | Assign the saved guests in order | Replace the complete list in order |

#### Partial guest updates

Use PATCH with the guest's current `version`. Omitted profile fields retain their values. Explicit null or blank values clear optional fields. Reject a supplied null or blank display name. Apply the same rules to active and retired guests. Editing profile information never changes retirement status.

#### Editing conflicts

- Use independent incrementing integer versions starting at 1, including for migrated rows. Return the current `version` in admin resource representations. Supply it in the JSON body for updates and lifecycle actions, and in the `?version=` query parameter for DELETE on either resource.
- Every episode PUT and DELETE requires the current episode version, even if the update omits `guestIds`. Editorial changes, including reordering, advance that version. Views, likes and edits to a guest's shared profile leave it unchanged.
- Each guest has an independent version. Require its current value for profile updates, retirement, reactivation and permanent deletion. Advance it on successful changes to the surviving profile. Check the zero-credit rule again on deletion.
- Reject stale versions with `409 Conflict` and leave all submitted changes unapplied. The editor must reload the affected resource before retrying.

#### Confirming a possible duplicate

On creation, return `409 Conflict` with the matching profiles if a choice is required. An editor can reuse an existing identity, explicitly reactivate a retired guest, or confirm a different person by resubmitting the reviewed IDs in `confirmedDuplicateIds`. Recompute matches before saving and compare the complete set of IDs, independent of order. If the set changed, return a fresh conflict with the current matches and create nothing. A general override flag cannot substitute for review.

On update, compare the proposed profile's matches with the current profile's matches, excluding the guest being edited from both sets. Only newly matching identities require review. Use the same conflict and confirmation protocol for those IDs and leave the original profile untouched until confirmed. Skip duplicate review for unrelated changes such as a new job title. If all reviewed candidates disappeared before confirmation, return the changed set as `candidates: []`. The editor can retry without confirmation.

#### Confirmed error handling

- Return `400` for invalid input, including missing required versions. Use the existing validation envelope with `code` set to `ValidationError`, a `message` and an `errors` dictionary of message arrays. Report all invalid assignments in one response under zero-based keys such as `guestIds[2]`. Unknown, repeated and newly assigned retired guests are field errors.
- Preserve that envelope for guest input across model binding, FluentValidation and service-level validation. For a well-formed array, combine all assignment problems before returning so a duplicate does not hide an unknown or retired guest. Keep unrelated error contracts intact.
- Return `401` for missing or invalid credentials, `403` for insufficient authorization and `404` for a missing resource addressed by its URL. A missing ID in an assignment list remains a `400`.
- Extend the existing Result-to-ProblemDetails filter for `409`. Include `title`, `status`, `detail`, a stable `code` and the context below. Keep versions, candidates and private counts out of public responses.

| Conflict code | Context | Editor action |
| --- | --- | --- |
| `Guest.VersionConflict` | `currentVersion` | Reload the guest |
| `Episode.VersionConflict` | `currentVersion` | Reload the episode |
| `Guest.DuplicateConfirmationRequired` | `candidates` array of complete admin guest profiles requiring review | Review possible matches |
| `Guest.HasAppearances` | `appearanceCount` across all episode states | Find and reconcile credits before deletion |

## Persistence and Migration Strategy

### Confirmed relational model

Use a positive integer primary key for `Guest`. Map each episode-owned appearance to `EpisodeGuest` with non-null foreign keys and an explicit `DisplayOrder`. Match each foreign key's type and signedness to its parent, including the existing MySQL `Episode.Id INT UNSIGNED`.

| Database rule | Purpose |
| --- | --- |
| Primary key `(EpisodeId, GuestId)` | Enforce one credit per guest per episode without a separate appearance ID. |
| Unique key `(EpisodeId, DisplayOrder)` | Prevent two guests from occupying the same position. |
| Index `(GuestId, EpisodeId)` | Find a guest's episodes in either catalog. |
| Foreign keys to Episode and Guest | Delete credits with their episode and restrict deletion of a referenced guest. |

### Confirmed transaction and concurrency rules

- Keep EF Core and transaction handling in Infrastructure using the scoped context and focused repository operations. Use application-managed numeric concurrency tokens on the two roots. Include the expected version in the database update or delete condition. Advance the episode version even for a credit-only edit. Avoid overwriting engagement counters during an editorial save.
- Save episode metadata, the version change and all changed credits in one transaction. For a changed list, validate the final list, remove old rows before inserting the ordered replacements and commit only after both steps succeed. This allows a position swap without transient unique-key conflicts. Roll back the entire edit on failure. Delete an episode and its credits atomically while preserving every guest.
- Serialize assignment, retirement and deletion for the affected guests. Lock guest rows in stable ID order. Use current reads after lock acquisition for eligibility, saved credits, versions and delete checks. If assignment commits first, retirement preserves that credit. If retirement commits first, reject the new assignment and roll back the episode edit. A concurrent guest deletion must never leave a dangling credit.
- Serialize writes that can change duplicate matches with one short database lock shared by all API instances. Acquire it before reading the current matches and hold it through the write and commit. Include creation, deletion and identity changes. Release the lock before returning a review request. On confirmation, acquire it again and repeat the check. Public reads and unrelated edits do not need this lock.

### Implementation checks

The base repository saves each write immediately. Keep every step of a multi-step save inside the same transaction and run it through the configured MySQL execution strategy. After a confirmed rollback, repeat the entire operation using fresh version, duplicate and eligibility checks. If commit acknowledgement is lost, verify the outcome before replaying any write. Never blindly repeat a create.

The context currently overrides relationship delete behavior with `ClientSetNull`. Ensure the effective EF mapping and MySQL constraints cascade from episode to credits and restrict guest deletion. Test deletion without loading the credits. Preserve deletion behavior for unrelated relationships.

### Confirmed migration scope

The local seed contains 209 episode insert statements and neither legacy guest column appears in them. Episode 14's full description identifies three guests, a host and an interviewer. Its summary names only one guest. Missing structured data leaves participation unknown. Inspect the actual target independently before deciding which rows need reconciliation.

1. Inventory the target across all episode states. Account for every structured credit, including blank names, orphaned photos, compound names and repeated appearances. An unresolved structured record blocks cutover until an editor approves a mapping or documents a reason for exclusion. Preserve the original values in the protected reconciliation records.
2. Include approved credits from historical descriptions without rewriting the descriptions. Track remaining description reviews in a separate backlog. They do not block launch. An empty list means no recorded credits and cannot establish that an episode had no invited participants.
3. Prepare a batch-reviewable mapping from each episode ID to stable guest references and ordered positions. Names and social links suggest candidates. Editors approve identities, roles and order before import. Never merge on a name, split a compound credit or promote a host to a guest automatically. Keep the guest reference to generated ID mapping stable on reruns.
4. Preserve valid, unambiguous photos. When photos conflict, use the editor-approved current photo or leave the field empty and retain all candidates for review. An unresolved photo preference alone does not block an approved identity.

### Confirmed cutover and recovery

1. Prepare separately reviewed MySQL scripts in the companion devstack for the two tables, constraints, initial versions, repeatable backfill and final column removal. Align fresh installs and seed data with the final schema. Rehearse the complete sequence on a restored copy, including restoration, lock duration and a second backfill before removal. The existing FULLTEXT index makes lock and copy behavior worth measuring.
2. Pause editorial writes and stop legacy writers. Verify a restorable backup covering the final pre-change state. Refresh the inventory against the frozen data and reconcile any drift before continuing.
3. Apply the expansion and approved mapping. Compare each episode's actual guest identities and order against the approved mapping. Check for unexplained omissions, duplicates, invalid positions and dangling references. Stop on discrepancies or an unverified backup.
4. Drain legacy readers before removing columns. **Drop `Episode.GuestName` and `Episode.GuestAvatarUrl` in the same cutover** once the checks pass. Coordinate the API and client switch, discard incompatible cache entries, verify the final schema and smoke-test public and admin flows before reopening writes. See [ADR 0002](../../../docs/adr/0002-guest-catalog-cutover.md).
5. If recovery is required, keep writes paused and preserve the current guest tables, mappings and all changes since the backup before restoring. Verify the restored catalog against the backup and reconcile subsequent edits before reopening writes. A panel cannot be reduced to one legacy credit without loss. Keep those writes protected until a compatible version can represent them. Clear incompatible caches and route traffic only to a compatible API and schema pair.

## Testing Decisions

### Regular CI and backend acceptance

Keep the existing Release build and test workflow independent of an external database. Use the existing EF Core InMemory provider with a fresh store per test where persistence is needed. Keep HTTP contract tests separate from service and persistence tests.

| Boundary | Required evidence |
| --- | --- |
| Domain and application | Extend the existing episode tests with xUnit, Shouldly and Moq. Exercise guest behavior through public methods and service results. Cover validation, duplicate confirmation, ordering, retirement and unchanged state after rejection. |
| HTTP | Extend the existing public episode HTTP harness with mocked application services. Send authenticated and anonymous requests through the actual admin routes, authorization middleware, binding, validation and filters. Assert JSON field presence, status codes, errors, cache headers and redirects. Compare OpenAPI with the approved contracts. |
| Cache and timing | Follow the existing episode service and HybridCache tests. Use a controlled UTC clock, real cache behavior and instrumented repository calls. Check warm hits, expiry across a scheduled release, changed names, invalidation failures and retry bounds without wall-clock sleeps. |

### Separate pre-release verification

The in-memory CI suite cannot establish MySQL behavior. Before deployment, run the following checks separately against disposable MySQL with the target engine, SQL mode and collation. Record the tested revision, setup, results and any failures. Missing evidence blocks deployment.

1. Exercise the real application services and repositories independently of the mocked HTTP suite. Verify foreign keys, unique positions, collation, literal wildcard search, stable paging, counts, full panels and deletion behavior.
2. Coordinate independent connections with explicit synchronization. Exercise both commit orders for competing assignments, retirement and deletion. Race two saves from the same version and two matching guest creations. Force failure between deleting and replacing appearances and verify persisted state from a new context.
3. Capture SQL counts for cold pages of one and fifty episodes. Bound retrieval to a page query, one guest batch for nonempty pages and a count when needed. Account separately for the catalog-wide release deadline lookup. Verify warm hits avoid repeated episode and guest reads. Report timings without adding a latency threshold.
4. Automate fresh-schema and legacy migration fixtures with synthetic data. Rehearse the complete backup, cutover, verification and recovery procedure separately on a restored catalog copy. Preserve evidence of approved mappings, exclusions, deferred reviews and recovery after new panel edits.
5. Run a manual end-to-end smoke test with the public and admin clients. Create two guests, assign and reorder them, publish, search and filter, correct one shared profile, then remove one credit and verify its other appearances. Include zero, one and multiple guests, retirement, duplicate confirmation and stale edits.

## Acceptance Criteria

Backend acceptance requires a passing Release build, the regular automated suite, matching HTTP contracts and updated OpenAPI. Deployment additionally requires the MySQL, migration, recovery and consumer evidence above. The scenarios below define expected outcomes for the implementation.

### Profile and episode workflows

| Scenario | Expected result |
| --- | --- |
| Prepare a name-only profile, assign it, then remove its last credit | The same profile remains available for reuse. |
| Save a guest, then cancel or fail the episode save | The profile remains available without a new credit. |
| Find a retired match during creation | The editor can explicitly reactivate the same identity or confirm a namesake. No automatic reactivation occurs. |
| Retire Ana after scheduling a panel, reorder the list, then publish | Ana stays credited. Once an editor saves her removal, adding her again fails until reactivation. |
| Save a title change with several invalid guest assignments | The editor can identify each invalid entry. Neither title nor credits change. |
| Add Bruno, then submit an older list reordered by another editor | Reject the stale edit. Bruno and the latest saved order remain intact. |

### Admin contracts

| Scenario | Expected result |
| --- | --- |
| Request admin episode list, episode detail or guest data without credentials | Return 401 without revealing profiles or unpublished credits. Public reads remain available. |
| Request an unchanged lifecycle state twice with the current version | Both return 200 with the same profile, version and timestamp. No cache eviction occurs. A stale version returns 409. |
| Search for namesakes across guest list pages | Default results contain active profiles in stable order. Explicit retired and all filters work independently of duplicate checks. |
| Filter admin episodes by guest ID and search term | Match across publication states before pagination, including drafts. Return all guest summaries without embedding guest versions. |
| Submit a missing ID, repeated ID and newly assigned retired guest together | Return one 400 with all three indexed errors. A missing resource requested directly returns 404. |
| Trigger each conflict through authenticated HTTP | Assert the exact 409 code and corresponding version, candidates or credit count. |
| Omit or null the guest list on update, then send an empty list | The first updates preserve all credits. The final update clears only this episode. |
| Submit a legacy `guest` field, alone or alongside `guestIds` | Return 400 with replacement instructions. No episode or credit changes persist. |
| Save a title correction, then reorder from an older form | Return 409 and preserve the new title and saved credits. Views and likes alone do not cause this conflict. |
| Submit a stale profile edit, retirement, reactivation or deletion | Each fails with 409. A successful profile edit leaves associated episode versions unchanged. |

### Identity, validation and lifecycle

| Scenario | Expected result |
| --- | --- |
| Confirm matches after another editor creates a new candidate | Return 409 with the revised candidates. Only confirmation of the current set permits creation of the namesake. |
| Change only a retired guest's title and explicitly clear their company | Preserve omitted fields, existing credits and retirement status. Do not trigger duplicate review. |
| Edit a social link to match another guest after normalization | Require confirmation of the new match. Exclude the edited profile and previously matching identities. |
| Submit a repository or post instead of a social profile | Reject the link without changing the guest. |
| Submit each trimmed field at its maximum length and one character over | Accept the boundary value and reject the longer value without truncation. |
| Save an extensionless LinkedIn image URL with query parameters, then change the social link | Preserve the exact photo URL. No sign-in, import or deletion occurs. |
| Replace or remove a guest photo | Update the profile without deleting the original stored image. |
| Reconcile a duplicate credited alongside the retained profile | Correct the episode to one credit and preserve the other guests' order. Remaining credits on any episode still prevent deletion. |
| Enter ` José   Silva ` when `jose silva` exists, or enter a different name with a matching GitHub or LinkedIn URL | Require explicit reuse or confirmation of a distinct person. Two missing links alone never trigger a match. |
| Deactivate a team member who also appeared as a guest | Guest credits and the guest profile are unchanged. |
| Retire a guest with a public appearance, then reactivate them | Search still finds the public appearance. New assignments fail until reactivation. |
| Attempt profile deletion with a single credit in each episode state | Each state independently prevents deletion. Explicit deletion succeeds after the last credit is removed. |

### Public discovery

| Scenario | Expected result |
| --- | --- |
| Schedule a guest's only episode, reach its UTC release time, then archive it | Public discovery excludes the guest before release, includes them at release and excludes them again after archival. |
| Publish a host-only episode | It remains visible with an empty guest list. |
| Read a panel through the public list and detail endpoints | Both return ordered `guests` without `guest`. Only detail adds the five extra fields. |
| Filter by Ana and search for Bruno, whose name is the only text match | Return their panel once with all guests in editorial order. |
| Search for a term found only in a guest's company | The episode does not match. |
| Compare unknown, unpublished-only and malformed guest IDs | The first two return indistinguishable empty pages. The malformed ID returns 400. |
| Search for a name matching two guests on one episode | One item and one count, with the full guest list. |
| Filter by one of two namesakes | Only that person's publicly visible episodes appear, including on cache hits. |
| Resolve a public numeric ID, a valid slug, a draft and a missing slug | Keep the canonical 301 redirect, successful detail and 404 responses for private or missing episodes. |

### Persistence and concurrent edits

| Scenario | Expected result |
| --- | --- |
| Save the same episode or guest from two sessions using the same version | Exactly one change commits, the other receives a version conflict and the winner's data survives. |
| Race deletion of an unused guest against assignment | A committed assignment blocks deletion. A committed deletion prevents assignment. No orphaned credits or partial episode changes exist. |
| Archive an episode and replace its credits between page selection and the guest batch | The response never combines a formerly public episode with the new private credits. |
| Credit Ana and Bruno, then reorder and reload | Both appear exactly once in the saved order. |
| Fail after old credits are removed but before their replacements are saved | The previous order, metadata and episode version all survive. |
| Delete an episode using a stale version, then retry with the latest version | The first attempt returns 409 with no changes. The second removes only that episode and its credits. |
| Race an assignment against retirement in both commit orders | Only an assignment committed before retirement becomes an existing credit. |
| Create the same previously unseen guest concurrently in two separate sessions | One profile commits and the other editor receives a review conflict with that profile. |

### Cache and query behavior

| Scenario | Expected result |
| --- | --- |
| Edit Ana's profile after two appearances | Both refreshed responses show the edit. Bruno is unchanged. |
| Warm filtered and unfiltered lists, old and new name searches and slug detail, then rename a guest | A successful local invalidation refreshes every affected view. Distinct guest IDs never share cached pages. |
| Cache an empty page before a known noon release and serve a hit at 11:59:50 UTC | The HTTP fresh and stale windows together allow at most ten more seconds. At noon a new request can discover the episode. |
| Fail cache invalidation after commit | The editor receives success, the write occurs once, retries are bounded and failures are observable. |
| Read protected guest or episode data while public entries are stale | Admin responses use current database values and prohibit HTTP storage. |
| Compare cold pages of one and fifty episodes with panels | Guest retrieval takes one batch per nonempty page. Episode counts and ordering are independent of panel size. |
| Repeat a warm list or detail request without edits or a release | The cached response avoids another episode or guest retrieval. |

### Migration and recovery

| Scenario | Expected result |
| --- | --- |
| Compare a fresh install and a migrated legacy fixture | Both have the same final schema, constraints and version rules. Unrelated episode metadata is preserved. |
| Repeat the backfill before dropping the old columns | Approved identities, links and ordering remain identical. |
| Leave a structured credit unresolved or a backup unverified | Cutover stops before column removal. Pending description reviews do not block release. |
| Reconcile one guest with conflicting photos and no approved choice | Import the guest without a photo and retain the candidates for review. |
| Rehearse cutover and recovery after a new panel is saved | The final schema lacks both legacy columns. Restoration and reconciliation preserve the new panel without silently dropping any participant. |

## Out of Scope

The first release excludes bulk profile merging, a standalone public guest endpoint, a searchable guest directory and automatic LinkedIn photo imports. Historical profile snapshots, frontend implementation and production migration execution are outside this backend specification.

## Further Notes

See the [glossary](../../../GLOSSARY.md) and [shared profile decision](../../../docs/adr/0001-shared-guest-profiles.md). Coordinate the approved pre-release contract changes with admin and public clients before rollout.
