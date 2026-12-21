# Episode guest verification

**Local release gates passed for nullable playback.** Tickets 15 and 16 passed locally. The [archive confirmation and rerun](#episode-117-archive-confirmation-and-release-gate-rerun) resolved the status of episode 117 and verified the corrected seed on a disposable restore. [Production release gates](#remaining-release-gates) remain open. Production was untouched.

## Tested working copies

- Backend base `7a1df08aa5ec9eeceb656d2fb6dec04e824d58e4` plus local changes. The source, tests and MySQL runner fingerprint was `576d29ae57b62ad39f17d6599f4e3879f086524acce171fa1f4b80f7a17e1592`. Reproduce with SHA-256 over the following output.
- Companion devstack base `d7ebf79cd28cbb9a3a32d490ccff68c0add71319` plus the local schema and migrations under `database/mysql/cafedebugdb`.
- UI base `0af4f90bb4d07a77a2a89f59abf08bf1fd02d638` plus local changes. The SHA-256 over repository-relative paths and Git blob hashes for the frontend sources, OpenAPI snapshot, lockfile and tests was `915d8bb53020b052a4e76ad0dfa6d79725237da780ce4a9fcc027be44310bf70`.

```sh
git ls-files -co --exclude-standard -- src tests scripts/test-episode-guests-mysql.sh | LC_ALL=C sort | while IFS= read -r filename; do if test -f "$filename"; then printf '%s\n' "$filename"; git hash-object "$filename"; fi; done | shasum -a 256
```

## Backend and HTTP checks

| Check | Observed result |
| --- | --- |
| `dotnet build cafedebug-backend.api.sln -c Release --no-restore` | .NET SDK 10.0.302, zero errors. NU1902 reported for MySqlConnector 2.4.0 in three projects. Track dependency remediation separately. |
| `dotnet test cafedebug-backend.api.sln -c Release --no-build --no-restore` | 307 passed. Twelve MySQL-only cases skipped by design and run separately. |
| [HTTP tests](../../../tests/cafedebug.backend.api.test/Api/Controllers) | Real authorization, binding, validation and filters with mocked services. Checked admin no-store, public redirects, guest field sets, indexed errors and OpenAPI. Conflicts expose `currentVersion` for `Guest.VersionConflict` and `Episode.VersionConflict`, `candidates` for `Guest.DuplicateConfirmationRequired` and `appearanceCount` for `Guest.HasAppearances`. |
| [Service tests](../../../tests/cafedebug.backend.api.test/Application/Podcasts/Services) and [persistence tests](../../../tests/cafedebug.backend.api.test/Infrastructure/Data/Repositories) | Confirmed stale saves, unchanged statuses, no eviction on rejection and two bounded attempts after a failed eviction. The committed edit survived and the guest test observed warning and error logs. Category invalidation and release during page load passed. |

## Disposable MySQL

Run [the MySQL script](../../../scripts/test-episode-guests-mysql.sh) with Docker and the sibling devstack checkout available. It creates a disposable database from the fresh schema. All twelve [MySQL tests](../../../tests/cafedebug.backend.api.test/Infrastructure/Data/Repositories/GuestMySqlTests.cs) passed on MySQL 8.0.46, InnoDB, `utf8mb4_0900_ai_ci`, with `ONLY_FULL_GROUP_BY,STRICT_TRANS_TABLES,NO_ZERO_IN_DATE,NO_ZERO_DATE,ERROR_FOR_DIVISION_BY_ZERO,NO_ENGINE_SUBSTITUTION`. Confirm these settings against the release target before deployment.

- Separate sessions covered simultaneous duplicate creation, guest version conflicts, competing panel edits, stale deletion and both commit orders for assignment against retirement and deletion. A failed replacement restored metadata and all credits. An injected lock-release timeout initially caused a second attempt after a committed insert. The execution strategy now returns the confirmed result on retry.
- The HTTP smoke test used real controllers, services, repositories and HybridCache. It created episodes with zero and one credit, assigned and reordered two guests, rejected a stale save, refreshed both appearances after a correction, and removed one credit while preserving the other appearance. The production clients were also exercised in the browser as recorded below.
- A metadata save paused after reading an episode while a second connection added 42 views and seven likes. A fresh read found both increments, the original credits and one editorial version increment. Stale guest edits, retirement, reactivation and deletion returned version conflicts. A fresh editor saw the saved name on both episodes with their original versions and the namesake unchanged.
- Archiving an episode and replacing its credits between queries preserved one public snapshot on list and detail. Renaming refreshed two appearances, old and new name searches, filters and slug detail, without changing co-guests or episode versions. Retired credits remained searchable. A controlled clock verified a filtered release, rescheduling and archival. At 11:59:50 the combined HTTP reuse window was ten seconds. Other instances and browsers may retain existing responses until expiry.
- Both cold pages required one deadline lookup, one episode query, one count and one guest batch. Recorded service times were 14.79 ms for one item and 10.95 ms for fifty. These are single observations without a latency threshold. An empty first page skipped the count and guest batch. Cold slug detail took two reads. Warm page and detail requests took zero reads.

## Ticket 15 client smoke test

On December 21, 2026, both Next.js production builds passed against the local API and a fresh disposable MySQL catalog. The generated admin client uses the guest and episode routes from the approved v1 OpenAPI contract. The web homepage, list and detail use the live catalog. The admin suite passed 75 tests and the web suite passed 87. Type checking passed in both apps and the generated client package. Web lint passed. Admin lint reported six existing warnings and zero errors.

The Chromium smoke test exercised the normal client routes with a fixture account and synthetic data.

| Journey | Result |
| --- | --- |
| Admin sign-in and duplicate review | Signed in through the login form, created two guests, reviewed the matching identity and explicitly created a separate profile with its own ID. |
| Episode assignment | Published episodes with zero, one and two credits. The public host-only episode omitted the guest section, and the panel displayed both credits in order. |
| Concurrent editing | Reordered the panel in one tab. The stale tab received 409 on save and delete and offered reload. |
| Shared correction and discovery | Corrected the guest name through the profile editor. Both public details updated. Filtering by that guest and searching for their co-guest returned the shared panel. The homepage displayed current credits from the API. |
| Retirement and removal | Retired a guest. Their published credit stayed visible and deletion returned the count of associated episodes. Removed the guest from the panel and verified the active picker excluded the retired profile. Reactivated the profile and verified its other public appearance remained discoverable. |
| Current-version deletion | Deleted the host-only episode using its current version and verified its public detail showed the unavailable state. |

## Mapping, cutover and recovery

In the companion devstack, follow `database/mysql/cafedebugdb/migrations/003-episode-guests/README.md`. Run `python3 -B -m unittest -v` and `python3 -B rehearse.py` from that directory. Three review tests and the synthetic rehearsal passed. The runner accepts no external database. Its sample approval file is `synthetic.json`.

- Eight fictitious episodes covered three ordered credits on episode 14, distinct namesakes, repeated identities, conflicting photos, an approved exclusion and deferred enrichment. The report retains original values and evidence. Unresolved structured records, stale sources and unapproved profiles blocked staging or verification.
- Two backfills preserved generated identities, order and metadata. MySQL rejected duplicate positions, duplicate credits, dangling links and deletion of a referenced guest. Source, profile and credit drift, an unverified backup, missing map export and missing writer or reader shutdown prevented removal. Continuing past a failed backup assertion initially bypassed the gate. The conditional DDL now preserves both columns even in that case.
- INPLACE failed with MySQL error 1846 on the FULLTEXT table. COPY with LOCK=SHARED succeeded. The ALTER elapsed time was 165,115 microseconds on the fixture. Total verification and cutover including client startup took 0.226 seconds. Both columns disappeared and fresh and converted table definitions matched, including FULLTEXT.
- Restoring the frozen fixture, separately preserving the changed catalog and reconciling the new guest, two credits, episode title and version reproduced the full post-backup state. No protected customer export was used.

## Ticket 16 restored catalog rehearsal

On December 21, 2026, the rehearsal used a disposable clone of the local development database. The source volume was mounted read-only during cloning and the original database stayed stopped. MySQL ran on loopback with the [settings above](#disposable-mysql) and REPEATABLE READ.

### Scope and preflight

- The raw dump of `Category`, `Episode` and `Banner` restored in 0.412 s and matched the source dump byte for byte. **The raw catalog failed preflight.** All 209 episodes lacked audio URLs, positive durations and slugs. Episode ID 117 had unsupported status `7`. No episode had a structured guest name or avatar. All 209 description reviews remain deferred, including episode 14. There were no structured exclusions.
- A separate exercise copy used migration 001 to generate slugs and category keys, a 4,331-second local audio sample for every episode and draft status for ID 117. Other original episode fields matched. Local banner and login fixtures isolated the browser tests. Two synthetic episodes supplied a published three-person panel and a draft sharing its first guest. Only these fixtures received identity and order decisions.
- The frozen 211-episode backup restored in 0.562 s. A fresh dump and inventory matched before conversion. The application could read the catalog and write login tokens only. No legacy writers were running.
- The legacy reader used the backend base [listed above](#tested-working-copies) with direct references to `Microsoft.IdentityModel.Tokens` and `System.IdentityModel.Tokens.Jwt` added only in the temporary publish project. The new API used the listed Release working copy. Both switches used Node 24.3.0 and the same standalone Next.js builds, web `O7fG9ZImig981qFGmegTO` and admin `lR9aULmIf5iyTu3uXWik_`. The devstack fingerprint for `database/mysql/cafedebugdb` using the same path and blob method was `d793ca0df23205f2ab2c0ce8b0103da4f31d7a04965da41af0552be9bf7197e7`.

### Cutover and lock measurements

The legacy API served the singular guest twice on the old schema. Stopping it discarded its process cache. MySQL showed zero application connections before the drop. On both passes, migration 002 added versions and migration 003 created the guest tables. Two independent imports each produced the same three IDs and four ordered credits. The exported maps matched across both databases. Verification checked initial versions, sources, profiles, positions and counts against the frozen inventory. Episode metadata and descriptions were unchanged.

After revalidation in the cutover session, one `ALGORITHM=COPY, LOCK=SHARED` ALTER dropped both `GuestName` and `GuestAvatarUrl`. Both passes retained the title and description FULLTEXT index and removed `GuestImport`.

| Pass | Verify and cutover | ALTER elapsed | Observed write-blocking lock span | Table copy stage |
| --- | ---: | ---: | ---: | ---: |
| Initial switch | 461.8 ms | 385.762 ms | 378.7 ms (73 of 89 samples) | 196.399 ms |
| Recovery | 455.8 ms | 370.434 ms | 362.5 ms (68 of 86 samples) | 183.580 ms |

The lock span runs from the first to the last granted `SHARED_NO_WRITE` or `EXCLUSIVE` sample on `Episode` in `performance_schema.metadata_locks`. Polls slept 4 ms between queries, so the spans are lower bounds. The MySQL filesystem reported 38 GiB available after recovery. Peak disk use was not measured.

The new API served only the converted schema. Both clients started with isolated caches and fresh Chromium contexts. The public detail showed the ordered panel and hid the draft. The signed-in editor saw the same order, version 1 and `no-store`. The observed editorial pause from account restriction at 15:01:39 UTC to enabling test edits at 15:05:42 UTC was about 4 minutes 3 seconds, including setup and manual checks. Only `Episode`, `Guest` and `EpisodeGuest` received edit privileges.

### Recovery after a panel edit

1. The admin client created a fourth guest, corrected the shared guest's company, moved the new guest to first place and changed the episode title. Both clients showed the four guests in order. After revoking edits and draining the clients and API, the exercise added 42 views and seven likes without advancing the editorial version.
2. The post-edit dump restored into a separate protected schema and matched in 0.515 s. Restoring the earlier frozen backup into the recovery schema took 0.672 s. After repeating the checked conversion, the rehearsal script compared changes in both directions and replayed the known fixture edits in one transaction. Reconciliation and full row comparison took 1.182 s.
3. All rows matched across the edited, preserved and recovered copies. The five tables held 32 categories, 211 episodes, four banners, four profiles and five credits. Their ordered dumps were byte-identical, including table definitions and auto-increment values. No orphaned credits remained. The panel retained guest IDs `4, 1, 2, 3` at positions 0–3, episode version 2, the corrected profile at version 2 and both counters. The draft kept guest 1 and episode version 1.
4. Fresh API and client processes served the recovered schema with edits disabled. Chromium verified the public search result, detail, guest order, corrected company and hidden draft. Authenticated admin reads confirmed the panel, versions, company, unchanged draft and `no-store`. From revoking edits at 15:06:05.676 UTC, the data comparison finished in 7.0 s, both clients were ready in 18.5 s and the browser pass was recorded at 15:06:52 UTC, about 46 s later. Writes stayed paused.

The disposable MySQL container, cloned volume, temporary credentials and dumps were removed after comparison. The private review, maps, lock samples and browser results stayed outside Git in a restricted temporary directory. The hashes below identify the files checked during the run.

| Artifact | SHA-256 |
| --- | --- |
| Raw catalog | `46b642ed6127a4139055b671c5c9cb3e568869fbb9e8069a321acdca732b3b73` |
| Frozen exercise backup | `f690003d4a2bd3332b7ce020b7eb681e6f2b5dc855fcd221aaeb43bfebc63126` |
| Fixture review and deferred inventory | `c46f6f9cdc0936664e1bd6e78d0d9e9c137f17cdb77cb7ce30259d14d14fd1de` |
| Both exported identity maps | `b55200dca242cd106bbb5cb40bce12f7db1a1ba709ee6ee46feec042787dcb79` |
| Edited, preserved and recovered catalog dumps | `5d863d6417fc9285cc8fa75da0cfed1bc9a771d20fd6c88080dbdde637803504` |

## Deferred playback compatibility

A later Release run passed 312 regular tests and 13 disposable MySQL tests. The MySQL runner exercises the original 12 cases against the strict schema, then relaxes only the two playback columns in the same disposable database. The additional case reads a legacy episode through public list, detail and admin services and edits its title with both playback fields still null.

The local web build passed 90 tests. Chromium checked the homepage, catalog and all four combinations of audio URL and duration against a loopback API and synthetic MySQL catalog at 1440, 768 and 390 pixels wide. Playback with only a URL acquired the file duration and continued during navigation to an unavailable episode. This run did not verify editing incomplete episodes through the separate admin UI.

The final checkout recheck passed 312 regular Release tests and all 13 disposable MySQL tests at backend revision `a408af04e472c25b2ef7061b675b25bb51f49d40`. The web suite passed 90 tests and the admin suite passed 80 at UI revision `fbd3c4ce942cbb0f6b7e60e4dc2467a5b431f20f`. The restored-catalog measurements above are from the earlier rehearsal builds.

## Nullable playback on the restored catalog

On December 21, 2026, a fresh logical restore of `Category`, `Episode` and `Banner` took 1.413 s on disposable MySQL 8.0.46. The dump matched the earlier raw catalog SHA-256 above. The development source stayed stopped and its volume was mounted read-only during cloning. This rehearsal used the backend and UI revisions above and companion devstack revision `bc6c81578336b908728682373a3c06a83e66e209`.

### Slugs and episode 117

- Migration 001 generated slugs for all 209 episodes. All matched the lowercase hyphenated format, were unique under the MySQL collation and contained at least one non-digit character. The longest was 100 characters. The unique index passed the final schema gate. The public API returned a 301 from every one of the 208 visible numeric IDs, and each redirect target returned the matching episode with both playback fields null. The paginated catalog returned the same 208 slugs.
- Episode ID `117` is stored as episode number `118`, titled `#115 Desenvolvimento Seguro`. Devstack commit `59ca313` seeded `7` in the legacy `Active` column. Commit `a0b433a` carried that value into `Status`. Publication was still unconfirmed during this rehearsal.
- The uncorrected copy failed `MigrationGuard_chk_5` before the versions phase made any persistent schema changes. The ordered catalog dump remained byte-identical. Setting only this row to `draft` for that exercise made it available to the editor and kept both public routes, `/117` and `/ep-118-desenvolvimento-seguro`, at 404. The later rerun used the archive-confirmed `published` status.

### Nullable migration

The initial expansion was already present. With catalog writers and readers paused, a verified backup, and a header-only verified media manifest, the companion `production/assemble.py` applied `backfill`, `defer`, `versions`, `guest-tables`, `import`, `cutover` and `verify`. Independent reruns of `backfill` and `import` produced identical results. The cutover removed both legacy guest columns, kept FULLTEXT and the positive-duration constraint, and left both playback columns nullable. Other original episode data matched the pre-cutover snapshot taken after the exercise status correction. All 209 historical description reviews remained deferred and no structured credits were blocked.

| Phase | Elapsed on the disposable copy |
| --- | ---: |
| Backfill | 126.0 ms |
| Defer playback enforcement | 615.7 ms |
| Add versions | 555.7 ms |
| Create guest tables | 129.6 ms |
| Import | 152.6 ms |
| Cutover | 430.8 ms, including 334.352 ms for the legacy column ALTER |
| Verify | 59.6 ms |

These are elapsed times. The blocking lock span and peak disk use were unmeasured. The final `require` phase rejected the incomplete media manifest at `PlaybackGate_chk_2`, preserving the nullable definitions and all 209 original rows' missing playback values. Synthetic media was added only to separate fixtures after these checks.

### Loopback API and Chromium smoke test

The Release API and standalone Next.js builds served the migrated copy. The web build ID was `7OJ7FdoQ-TUX95QwlBEi_` and the admin build ID was `EOvFOpv2sPzcJl_rsK_ll`. The browser allowed only loopback requests.

| Check | Observed result |
| --- | --- |
| Public homepage, catalog and detail | The catalog and detail handled all four audio URL and duration combinations. The homepage offered playback for the URL-only fixture. Detail showed “Áudio indisponível” when no URL was present. Chromium played the URL-only and complete fixtures and measured two seconds from the audio file. The web numeric route redirected to the canonical slug. |
| Search and category | Searching `sao tome` within the fixture's category returned `Nullable São Tomé`. The same search in another category returned no rows. |
| Admin editing | A signed-in editor saved a title change on a restored episode with both playback fields null. Separate URL-only and duration-only fixtures preserved their existing field when the editor left both inputs blank. ID 117 opened as a draft. |
| Admin creation | The editor blocked submission with both playback fields missing. Supplying a direct URL and a positive duration returned HTTP 201. |

The final database comparison confirmed that the 209 original episodes on the exercise copy still had both playback fields null and the raw cloned source still matched the verified backup.

## Episode 117 archive confirmation and release gate rerun

The public archive lists Café Debug's `#115 Desenvolvimento Seguro` on March 13, 2023. The title and date match local episode ID `117`, stored number `118`. The companion seed now uses `published` for that row and preserves its publication timestamp and other fields. [iVoox episode page](https://www.ivoox.com/en/115-desenvolvimento-seguro-audios-mp3_rf_104489124_1.html), [Podcast Republic archive](https://podcastrepublic.net/podcast/1367730836).

- A full fresh schema and seed load passed on disposable MySQL 8.0.46. The seeded row had the expected ID, stored number, slug, timestamp and `published` status. The seeded catalog had zero unsupported statuses.
- A fresh clone of the stopped development catalog restored in 0.495 s and matched the original raw dump hash. On the disposable restore, only ID 117's status was copied from the corrected seed after matching the ID, stored number, title and publication date. Its editorial timestamp stayed unchanged. Preflight found no unsupported statuses after the correction.
- `backfill`, `defer`, `versions`, `guest-tables`, `import`, `cutover` and `verify` passed. The backfill and import reruns matched in separate sessions. All 209 slugs passed format and uniqueness checks and all episode versions started at 1. The cutover took 610.2 ms, including 503.878 ms for the legacy column ALTER. The lock span and peak disk usage were unmeasured. The strict `require` phase rejected the incomplete manifest at `PlaybackGate_chk_2`. The nullable path preserved both missing playback fields on all 209 original episodes. The 209 description reviews remained deferred and zero structured credits were blocked.
- The Release API and standalone web and admin builds above passed loopback smoke tests. The public list returned all 209 originals and each numeric ID returned a 301 to its canonical detail. Chromium followed `/episodes/117` to `/episodes/ep-118-desenvolvimento-seguro` and showed the published episode with unavailable audio. Category filtering and accent-insensitive search passed. Synthetic URL-only and complete fixtures played in the browser. In admin, a metadata-only save on episode 117 preserved its `published` status and both null media fields. Blank inputs preserved existing partial values on separate fixtures. New episode creation required both media fields.
- The final comparison found all 209 original rows still missing both media fields. The raw clone matched the original dump byte for byte. The disposable database, cloned volume and private working artifacts were removed, and the original development database stayed stopped.

## Published playback manifest and strict enforcement rehearsal

On December 21, 2026, all 209 catalog rows matched distinct publisher clips. The manifest has one HTTPS MP3 URL and one measured duration per episode ID. Each URL returned a valid `206` audio response. There were zero missing or unreachable media pairs. The local migration-format `media.csv` was kept outside Git with its row-level evidence and gap report. Its SHA-256 is `3afce2488d6d910d01ef729842546aecbbdf73b4c026e82573322fc395a31d51`. [Publisher RSS feed](https://www.omnycontent.com/d/playlist/f7f86f6a-2fbd-4ac7-ab53-b01900e5d187/06aad3f7-5237-465a-af7b-b03c0125d480/6e1f8df8-745a-4def-a379-b03c0125d4a5/podcast.rss).

- After the nullable cutover and a verified fresh backup, the strict `require` batch completed in 552.0 ms on disposable MySQL 8.0.46. All 209 URL and duration pairs matched the manifest exactly. MySQL rejected null playback fields and zero duration. Episode metadata, slugs, versions, FULLTEXT and the guest tables were preserved. The source catalog stayed stopped throughout.
- Chromium played and sought in seven sampled URLs. Five durations agreed within one second. ID 86 measured 3,352 seconds in the manifest and 3,412.376 seconds in the browser. ID 91 measured 3,453 seconds in the manifest and 3,513.678 seconds in the browser. The web player at the time used the stored duration as its seek limit. Triton can insert ads per request. [Triton Digital delivery documentation](https://help.tritondigital.com/docs/podcasting-faq).
- The follow-up web fix passed 94 tests, lint, and the standalone build. Chromium served episode metadata from a loopback API fixture and played the actual archive MP3s. Both the detail and persistent players used the manifest fallback while the audio request was held, then switched to the browser's duration. For ID 86 the controls sought to 3,362 s and 3,369 s, beyond the 3,352 s fallback. For ID 91 they sought to 3,463 s and 3,470 s, beyond the 3,453 s fallback. Local fixtures also checked a shorter audio file and restarting the active episode without losing its measured duration.

## Remaining release gates

1. Refresh the target inventory before deployment and rerun the status and slug gates. If the target contains the same invalid episode 117 row, handle the reviewed `published` correction separately before running the guarded migration. Secure editorial approval for any structured mappings or exclusions. Deferred description reviews alone do not block release.
2. Follow the [nullable catalog procedure](../../../DEPLOYMENT.md#public-episode-catalog-schema-rollout). Verify media against the target catalog and include the verified web player fix for dynamic runtimes in any strict production rollout. Never promote fixture values.
3. Confirm the target MySQL settings, disk budget, maintenance window and cache purge plan with the release operator. The local timings include no production traffic or downstream caches. Obtain separate approval before production work. Follow [ADR 0002](../../../docs/adr/0002-guest-catalog-cutover.md) and the companion `migrations/production/README.md` for all media inventories. Use 003 for protected guest review and recovery.
