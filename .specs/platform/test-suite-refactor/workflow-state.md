# Test suite refactor workflow state

## State

**Review approved.** T01–T10 are complete. The refactor passed hosted validation on [catalog PR #89](https://github.com/JessicaNathany/cafedebug-backend.api/pull/89).

## Classification and skills

- Cross-cutting test and Platform/CI refactor using the full specification workflow.
- `$spec` defined the requirements, design, and validation tasks. `$build` implemented the approved changes and records evidence for `$review`.
- Existing [platform workflow state](../aws-s3-image-storage/workflow-state.md) provided the state format. The project documents and current working tree provided the baseline.

## Paths changed

- [Fast controller tests](../../../tests/cafedebug.backend.api.test/Api/Controllers) and [HTTP contract tests](../../../tests/cafedebug.backend.api.test/Api/Http), with shared test setup and scoped scenarios.
- [Integration project](../../../tests/cafedebug.backend.api.integration.test), [solution](../../../cafedebug-backend.api.sln), and [package versions](../../../Directory.Packages.props). The project owns the MySQL lifecycle, schema variants, persistence cases, and HTTP end-to-end cases.
- [API entry point](../../../src/cafedebug-backend.api/Program.cs) and [API project](../../../src/cafedebug-backend.api/cafedebug-backend.api.csproj) expose startup to the integration project and isolate its configuration before services are registered.
- [GitHub Actions workflow](../../../.github/workflows/ci-cd.yml), [reporting scripts](../../../.github/scripts), [coverage settings](../../../tests/coverage.runsettings), [tool manifest](../../../.config/dotnet-tools.json), and [compiler diagnostics configuration](../../../Directory.Build.targets).
- [Contributor guide](../../../docs/CONTRIBUTING.md), [deployment guide](../../../DEPLOYMENT.md#ci-and-pull-requests), both README test sections, [legacy MySQL command](../../../scripts/test-episode-guests-mysql.sh), and [episode guest verification links](../../podcasts/episode-guests/verification.md).

## Baseline evidence

- On the working tree at `5074fef` with SDK `10.0.302`, `dotnet test cafedebug-backend.api.sln -c Release --no-restore --nologo --verbosity quiet` passed 312 cases and skipped 15 MySQL cases. The build emitted compiler warnings.
- The prior MySQL runner used a sibling schema and invoked strict, nullable, and three incompatible layouts. The [checked-in fixture](../../../tests/cafedebug.backend.api.integration.test/Fixtures/Schema/README.md) records the source revision and checksum.
- The working tree contains pending OpenAPI and Postman edits in `ci-cd.yml`. The design accounts for their existing artifact and `build-test` dependencies.

## Baseline scenario map

| Baseline | Implemented location |
| --- | --- |
| Five public episode action tests and three image authorization cases | `Api/Controllers/Public/EpisodesControllerTests` and `Api/Controllers/Admin/ImageControllerAuthorizationTest`. Public responses, redirects, and cache headers have focused cases. |
| 11 public HTTP episode, 29 admin HTTP episode, and 26 admin HTTP guest cases | `Api/Http/{Public,Admin}`. Preserve status codes and errors, binding and validation, guest privacy and ordering, auth, cache headers and OpenAPI. Shared hosting lives in `Api/Http/Fixtures`. |
| Three `GuestMySqlTests` methods for strict readiness, incompatible readiness, and deferred playback | `Persistence/CatalogSchemaTests`. The incompatible case now has separate rows for the legacy guest column, absent FULLTEXT index and missing mapped version. |
| `GuestMySqlTests` metadata and engagement, lock-release retry, competing panels, assignment and lifecycle commit ordering, panel rollback and cascade, stale update, and concurrent duplicate creation | `Persistence/GuestEpisodeWriteTests`. |
| `GuestMySqlTests` filtered release, archive snapshot, batch and warm cache, and discovery after guest correction | `Persistence/PublicEpisodeQueryTests`. |
| `GuestMySqlTests` HTTP round trip | `EndToEnd/GuestEpisodeHttpTests` exercises empty panels, ordered edits and stale rejection, a rename through warm public reads, and removal that preserves other appearances. `EndToEnd/ApiStartupTests` also exercises the real startup path and configured database probes. |
| `EpisodeReadTests` and `GuestProfileTests` | MySQL-dependent scenarios moved into `Persistence/EpisodePersistenceTests` and `GuestProfilePersistenceTests`. Fast in-memory tests continue to cover provider-independent logic and simulated commit or cache failures. |
| `EpisodeMySqlCommandTests` | Stays in the fast suite as a SQL command-shape check. The persistence cases exercise affected write behavior against real MySQL. |

## Acceptance evidence

| Tasks | Local result |
| --- | --- |
| T01–T02 | The scenario map records the baseline and destinations. The fast suite passed 328 tests with zero skips, including all 104 controller and HTTP cases. The Linux test run passed with no Docker socket and networking disabled. |
| T03–T04 | The fixture hash matched its recorded upstream SHA-256. Both Release runs passed the 45-test integration suite with zero skips. Fixture tests confirmed MySQL 8.0.46, InnoDB, collation, data isolation, and teardown after success and exceptions. The schema variants and controlled concurrent sessions ran in one serialized collection because MySQL named locks are server-wide. A run without a daemon and a run with invalid SQL in a temporary fixture each failed with a setup diagnostic. |
| T05 | The real API exercised both health probes against the fixture MySQL database and rejected an anonymous admin write. Startup tests also passed with invalid ambient configuration and confirmed an invalid host option produces a startup error. |
| T06 | Audited restore and one Release build succeeded. Both report-producing test commands generated TRX. A real failing integration TRX retained the failure and allowed the fast coverage and quality summary to publish. Report regression cases cover zero executions, MySQL skips, and missing or invalid reports. |
| T07 | The reporter merged the suites from OpenCover through ReportGenerator 5.5.12. A regression fixture proved a shared line is counted once and complementary branches are both retained. The full run produced Cobertura and HTML with 79.08% line and 67.04% branch coverage. |
| T08 | Six projects emitted SARIF 2.1 logs. The summary reported 107 active warnings, 44 notes, and zero errors. The raw logs retain suppressed diagnostics. Regression cases cover empty and malformed SARIF and validate report handling independently of the build exit code. |
| T09 | The Release solution command, separate project commands, and compatibility wrapper ran successfully. `actionlint`, `bash -n`, and all seven reporting regression tests passed. |

## Review outcome

| Acceptance | Evidence after review |
| --- | --- |
| AC1 | Restored the repeated-request cache scenario on the same running API with an advancing clock. The Docker-free suite passed 327 tests. |
| AC2–AC3 | The Testcontainers suite passed 46 tests with zero skips, including the schema variants and the real HTTP pipeline. Fixture startup errors now retain both the original cause and any cleanup failure. |
| AC4 | The clean refactor worktree reproduced the workflow and generated separate TRX reports. Invalid and missing report cases fail reporting while available output remains publishable. |
| AC5 | Coverage now requires every production assembly in both formats and identical instrumented point inventories before merging. Local coverage was 79.10% for lines and 67.04% for branches. |
| AC6 | SARIF report validation now requires arrays for runs and results. All six project reports were generated. Ten reporting regression tests and `actionlint` passed. |
| AC7 | Verified contributor commands, artifact names, permissions, audit gates, and rollback guidance. The upstream schema snapshot matches its documented SHA-256, including its original whitespace. The review worktree excludes the separate OpenAPI and Postman changes. |

## Hosted validation

The [Build & Test run](https://github.com/JessicaNathany/cafedebug-backend.api/actions/runs/50944957981) passed for `b252a33` on a fork pull request targeting `main`. Both suites and all three uploads succeeded in 1 minute 44 seconds. The downloaded TRX files recorded 327 fast tests and 46 MySQL tests with zero skips, including all three incompatible schemas. The coverage artifact contained both suites' raw data and merged Cobertura and HTML with 79.10% line coverage and 67.04% branch coverage. The code quality artifact contained six SARIF 2.1 reports. Partial-report behavior was verified locally with failed test and invalid report inputs. The rollback procedure remains in the [deployment guide](../../../DEPLOYMENT.md#ci-and-pull-requests).
