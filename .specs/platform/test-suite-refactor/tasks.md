# Test suite and CI reporting tasks

Each task has a completion check and maps to the [acceptance criteria](spec.md#acceptance-criteria). Complete tasks in order except where they explicitly share no prerequisites.

| Task | Work | Acceptance | Evidence to record |
| --- | --- | --- | --- |
| T01 | [x] Capture the baseline case inventory for direct controllers, HTTP contracts, MySQL, and EF simulations. Map each behavior to a destination, including strict and nullable playback and all three incompatible schema invocations. | AC1, AC2 | Baseline TRX or test list and a reviewed mapping from current case or runner scenario to its destination. |
| T02 | [x] Reorganize the fast API tests. Keep direct controller tests by feature and move harness-driven tests to the separate HTTP folders. Split cases with independent outcomes and extract small setup helpers where repetition obscures a scenario. | AC1 | Fast suite passes with Docker unavailable. Cases under review show explicit Arrange, Act, Assert and cover the T01 public, admin, and image outcomes. |
| T03 | [x] Add the integration project to the solution and register centralized Testcontainers and MVC testing package versions. Add the audited schema fixture and implement the xUnit collection and per-test database lifecycle. | AC2, AC3 | Fresh checkout validates image readiness, schema checksum and MySQL properties, unique test databases, and cleanup. An unavailable Docker daemon, a container startup failure, and a broken schema each produce an actionable setup failure. |
| T04 | [x] Move persistence and readiness cases in T01 to Testcontainers and keep provider-independent simulations in the fast suite. Exercise the original shell variants separately. Use controlled concurrent sessions for locking, rollback, race, and retry cases. | AC2, AC3 | Integration TRX and mapping show all prior MySQL and relational cases, including every legacy variant, with zero skips. Independent repeated runs pass and clean up. |
| T05 | [x] Build the per-test web host and add a smoke test that verifies fixture settings reach service registration at the real application entry point. Move the existing HTTP-to-MySQL journey into focused cases. | AC2, AC3 | HTTP cases reproduce admin auth and persisted guest and episode behavior through the actual application. Startup consumes only fixture configuration even with local settings present. A host startup failure is visible, and fixture cleanup runs when startup or a test fails. |
| T06 | [x] Update `Build & Test` to run fast and MySQL integration suites separately from the existing Release build. Publish per-suite TRX, count executed cases and skips, and retain test status when publishing. | AC4, AC7 | Workflow diff preserves triggers, check name, dependencies and permissions. Validate both successes and a failure in either suite. Validate missing, malformed, zero-executed, and skipped-integration report cases. |
| T07 | [x] Configure Coverlet for both formats and add a pinned ReportGenerator merge of the two OpenCover inputs. Publish suite and merged coverage and HTML and display summary metrics. | AC5 | Synthetic suite inputs share a line and take opposite branches. Expected unique line and branch totals match the merged report. Validate missing and malformed coverage inputs and inspect generated artifacts. |
| T08 | [x] Add per-project compiler and analyzer SARIF output to the existing Release build. Publish raw SARIF and summarize counts by severity and rule. | AC6 | Validate no-warning, warning, missing, and malformed report fixtures. Check multiple projects produce distinct files and verify that ordinary warnings preserve existing severity without hiding build or audit failures. |
| T09 | [x] Document local commands and test placement in contributor docs, fixture maintenance and the runner transition, and GitHub Actions report usage and rollback in deployment guidance. Check existing consumers of `scripts/test-episode-guests-mysql.sh` before changing it. | AC3, AC7 | Verify commands against the implementation and confirm CI needs only the checkout, SDK, and Docker for these tests. Review historical links and keep the existing path as a wrapper where callers rely on it. |
| T10 | [x] Validate delivery in a GitHub Actions PR run and compare both suites with T01. Review run time, check status, artifact contents, fork PR permissions, and the rollback procedure. Record evidence in workflow state. | AC1–AC7 | PR run URL, per-suite totals and artifacts, merged coverage and SARIF summary, repeat integration timing, and failure-path logs. Confirm no credentials or production data in the uploaded outputs. |

## Local validation commands

Run from the repository root after implementation. Docker is required for the integration project and the full solution run.

```sh
dotnet test tests/cafedebug.backend.api.test/cafedebug.backend.api.test.csproj -c Release
dotnet test tests/cafedebug.backend.api.integration.test/cafedebug.backend.api.integration.test.csproj -c Release
dotnet test cafedebug-backend.api.sln -c Release
```
