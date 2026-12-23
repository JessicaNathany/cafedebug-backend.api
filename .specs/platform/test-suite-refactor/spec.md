# Test suite and CI reporting refactor

## Goal

Make controller and integration failures easier to diagnose, exercise the API against a disposable MySQL database on every CI run, and publish test results, coverage, and .NET code quality diagnostics in GitHub Actions.

## Baseline behavior

- The [existing xUnit project](../../../tests/cafedebug.backend.api.test/cafedebug.backend.api.test.csproj) hosted direct controller tests, HTTP contract tests, in-memory EF tests, and real MySQL tests. Its `EpisodeHttpTestApp` harness assembled a separate app and could substitute application services.
- `GuestMySqlTests` included persistence and HTTP coverage. Its custom skip attribute and the original [shell runner](../../../scripts/test-episode-guests-mysql.sh) depended on an environment-provided database connection, a sibling schema file, and manual schema variants. The Release baseline passed 312 cases and skipped all 15 MySQL cases. See the [scenario map](workflow-state.md#baseline-scenario-map) for the new locations.
- [Build & Test](../../../.github/workflows/ci-cd.yml) already published TRX, Cobertura, and a job summary by summing coverage totals across files. Adding a second coverage-producing suite requires an overlap-aware merge. The [deployment guide](../../../DEPLOYMENT.md#ci-and-pull-requests) documents the required check and deployment dependency.

## Acceptance criteria

| ID | Outcome | Evidence |
| --- | --- | --- |
| AC1 | Developers can run direct controller, HTTP contract, and other fast tests through the existing project on a machine without Docker. Tests follow Arrange, Act, Assert, with one outcome per case, explicit scenario inputs, and small reusable setup. Public and admin tests are easy to locate by feature. | Fast project passes without Docker. Review representative direct, HTTP, and parameterized tests and the baseline scenario mapping. |
| AC2 | The solution includes a dedicated integration project. Its persistence cases exercise real MySQL behavior, and its API end-to-end cases boot the normal ASP.NET Core entry point and exercise HTTP, application services, repositories, caching, and real MySQL. Existing controller, HTTP, and persistence behavior coverage moves with the refactor. | Run the integration project on a clean checkout with Docker. Verify coverage of the 15 existing MySQL cases and each legacy schema variant, plus the existing controller, HTTP, and EF behavior inventory. |
| AC3 | The Testcontainers fixture starts and cleans up disposable MySQL. Tests own their database and seed data, and schema variants and hosts are isolated. A missing Docker runtime, broken schema, or failed startup results in a visible test failure. | Repeat the integration run. Show setup failure diagnostics, prove separate test schemas and cleanup on success and failure, and verify concurrency cases still use separate sessions. |
| AC4 | The existing `Build & Test` check runs both test projects on PRs and pushes to `main`, and a test failure in either project fails the check. The check publishes separate fast and integration test counts and TRX files. Integration reports with skips, zero executed tests, or missing or malformed output fail the check. | Successful PR run with both suites, failure-path evidence, raw TRX artifacts, and the job summary. |
| AC5 | GitHub Actions publishes per-suite Cobertura and merged production line and branch coverage with an HTML report. Shared source hits and denominators are merged once. Incomplete or malformed reports are visible and cause the check to fail. | OpenCover fixtures with a shared source line and complementary branch hits verify merged counts. A successful PR run shows merged coverage and downloadable raw and rendered artifacts. |
| AC6 | The existing Release build emits a .NET compiler and analyzer report. GitHub Actions summarizes counts by severity and rule and provides per-project SARIF artifacts, including on test failure where files exist. Existing warnings remain diagnostic, and existing build and dependency-audit failures still fail the check. | A zero-finding SARIF fixture succeeds, a warning appears in summary and raw SARIF, and missing or malformed logs fail reporting. Verify read-only permissions on the workflow and visibility on a PR run. |
| AC7 | Contributors can run either project and understand where to place tests and find reports. CI changes keep the current check identity and deployment dependency and avoid production data, credentials, and external reporting services. | Contributor and deployment documentation review, rollback instructions, and a permissions and artifact review against the PR diff. |

## Scope

The implementation covers test layout and setup, the MySQL harness, narrowly scoped startup testability changes if needed, GitHub Actions reporting, and contributor documentation. Existing API contracts, production schema and deployment configuration are outside the refactor. Coverage percentages and analyzer warning counts are reported without new thresholds.
