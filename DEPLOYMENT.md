# Production deployment

GitHub Actions validates changes. Railway builds the root Dockerfile and deploys successful commits from `JessicaNathany/cafedebug-backend.api`, branch `main`.

## Production service

| Setting | Value |
| --- | --- |
| Railway project | `cafedebug-backend.api-railway` |
| Environment | `production` |
| Service | `cafedebug-backend.api` |
| Source | `JessicaNathany/cafedebug-backend.api` |
| Branch / root directory | `main` / repository root |
| Builder / Dockerfile | Dockerfile / `/Dockerfile` |
| Automatic deployments | Enabled |
| Wait for CI | Enabled |
| Health check / timeout | `/health/ready` / 300 seconds |
| `PORT` / public target port | `8080` / `8080` |
| Deployment identity | Git commit SHA |

These are the required settings; verify them in Railway when configuring or auditing production. Workflow changes alone do not configure Railway or GitHub branch protection.

Keep existing database, storage, SMTP, JWT variables, domain, region, and replica configuration. Never copy secret values into this document or CI logs. The root container listens on port 8080 and runs as a non-root user. Its restore layer includes central package versions and the SDK configuration.

## AWS S3 image storage

The API uploads only administrative images. It uses the AWS SDK default credential chain, so Railway must supply standard AWS credentials and must never receive them through `appsettings.json`, source code, CI logs, or screenshots.

### AWS owner setup

1. Confirm that the existing bucket uses **Bucket owner enforced** object ownership. Keep ACLs disabled; the API does not send a public object ACL.
2. Create a dedicated IAM user for Railway, such as `cafedebug-api-railway-s3`, and attach an identity policy containing only `s3:PutObject` and `s3:DeleteObject` for the image prefixes. Replace `{bucket}` before applying it:

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Effect": "Allow",
         "Action": ["s3:PutObject", "s3:DeleteObject"],
         "Resource": [
           "arn:aws:s3:::{bucket}/images/*",
           "arn:aws:s3:::{bucket}/episodes/*",
           "arn:aws:s3:::{bucket}/banners/*",
           "arn:aws:s3:::{bucket}/team-members/*",
           "arn:aws:s3:::{bucket}/contributors/*"
         ]
       }
     ]
   }
   ```

3. Add this bucket policy after replacing `{bucket}`. It grants anonymous `s3:GetObject` only for the image prefixes; it does not grant public listing, writing, deletion, or access to other prefixes.

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Sid": "PublicReadCafeDebugImages",
         "Effect": "Allow",
         "Principal": "*",
         "Action": "s3:GetObject",
         "Resource": [
           "arn:aws:s3:::{bucket}/images/*",
           "arn:aws:s3:::{bucket}/episodes/*",
           "arn:aws:s3:::{bucket}/banners/*",
           "arn:aws:s3:::{bucket}/team-members/*",
           "arn:aws:s3:::{bucket}/contributors/*"
         ]
       }
     ]
   }
   ```

4. Public reads through a bucket policy require the effective account and bucket Block Public Access settings to permit that policy. Keep `BlockPublicAcls` and `IgnorePublicAcls` enabled because ACLs are not used. If organization-level controls prevent the narrow public-read policy, stop and obtain an AWS-owner decision; do not relax account-wide controls.
5. Do not add S3 CORS: browsers display returned image URLs, but upload and delete requests continue to go through the authenticated API.

### Railway variables and credential rotation

Set the following variables in the Railway production service. `ServiceUrl` must be absent in production.

| Variable | Value |
| --- | --- |
| `AWS_ACCESS_KEY_ID` | Access key for the dedicated IAM user |
| `AWS_SECRET_ACCESS_KEY` | Corresponding secret access key |
| `Storage__AWS__S3__Bucket` | Existing bucket name |
| `Storage__AWS__S3__Region` | Existing bucket region |
| `Storage__AWS__S3__BaseUrl` | `https://{bucket}.s3.{region}.amazonaws.com` |
| `Storage__AWS__S3__ForcePathStyle` | `false` |
| `Storage__AWS__S3__UseHttp` | `false` |

Rotate credentials by creating a second access key for the dedicated identity, updating both Railway secret variables, and validating an authenticated upload/delete after the deployment. Only then disable and delete the old key. Never echo a value while configuring or validating it.

## CI and pull requests

`CI` runs on PRs targeting `main` and on pushes to `main`. The required `Build & Test` job runs the following checks.

1. Uses the SDK from `global.json` and caches NuGet packages.
2. Restores the solution with direct and transitive dependency auditing. High/critical vulnerabilities (`NU1903`/`NU1904`) and audit retrieval failures (`NU1900`) fail CI. Lower severity vulnerabilities remain warnings.
3. Builds Release once and collects per-project compiler and .NET analyzer diagnostics as SARIF. It then runs the fast project and the Testcontainers MySQL integration project from that build.
4. Collects coverage for each test project and merges production line and branch hits across both suites. The metrics exclude test assemblies and generated source files.
5. Publishes test results, coverage, and active analyzer diagnostics in the job summary. Open `test-results` for the per-suite TRX files, `coverage-results` for the raw and merged data and HTML coverage report, and `code-quality-results` for the full SARIF files. Available reports are uploaded after failures.

Failed tests, integration skips, and missing or unreadable reports fail the check. Coverage and analyzer warnings are informational. Superseded PR runs are cancelled. Main runs use distinct concurrency groups and finish independently. `Build & Test` has a 20-minute timeout and read-only repository permissions.

Railway performs its production image build. GitHub releases are created manually for intentional version milestones.

If this refactor breaks the required check, revert the test-project and reporting changes together and rerun `Build & Test`. Preserve the existing status-check name, workflow triggers, and unrelated workflow steps. Review the job summary and available artifacts before rolling forward.

## Protect main

A repository administrator must configure an **active** branch ruleset targeting `refs/heads/main`, with no routine bypass actors:

- Require a pull request and one approving review.
- Dismiss stale approvals when new commits are pushed.
- Require resolved review conversations.
- Require the `Build & Test` status check, with GitHub Actions as the expected source.
- Require the branch to be up to date with `main`.
- Block force pushes and branch deletion.
- Allow squash merging only; disable merge commits and rebase merges in repository settings.

Register `Build & Test` only after its first successful PR run, then activate the rules before merging. Do not require the retired `Build` or `Test` checks. Repository write access alone does not grant permission to change these settings.

The reviewed payload is [main-ruleset.json](docs/main-ruleset.json). After the first successful `Build & Test` PR run, an administrator can apply it with:

```bash
gh api repos/JessicaNathany/cafedebug-backend.api/rulesets --method POST \
  --input docs/main-ruleset.json
gh api repos/JessicaNathany/cafedebug-backend.api --method PATCH \
  -F allow_squash_merge=true -F allow_merge_commit=false -F allow_rebase_merge=false
```

Inspect existing rulesets first and update an equivalent rule instead of creating a duplicate. The status check source ID `15368` is GitHub Actions, verified from this repository's existing CI checks.

## Railway setup and rollout

1. Verify the service source and target branch in the table above. The Railway GitHub integration must have access to Jessica's repository and a project member must have contributor access.
2. Enable automatic deployments and **Wait for CI** in the service settings. The `push: main` workflow is required for this gate.
3. Set `PORT=8080`, health check `/health/ready`, and timeout 300 seconds. Preserve all unrelated settings. Setting changes should not launch an unvalidated deployment; apply them without redeploying while preparing the PR.
4. Verify the PR's `Build & Test` run, its three report artifacts, and the summary. Activate branch protection before merge.
5. After an approved squash merge, verify the main push CI succeeds before Railway starts the deployment. Failed CI must prevent automatic deployment.
6. Verify the Railway deployment commit matches the merged main commit and readiness passes before traffic switches.
7. Check the public readiness endpoint without printing its response body:

   ```bash
   curl --fail --silent --show-error --output /dev/null \
     https://cafedebug-backendapi-production.up.railway.app/health/ready
   ```

8. With an administrator token, upload a disposable image through the API, open only its returned public URL, delete it through the API, and confirm that it is no longer publicly available. Do not record the token, access-key values, or image request body in the rollout evidence.

Record the PR check/run URL, main CI URL, commit SHA, Railway deployment ID/status, readiness HTTP result, and pass/fail result of the authenticated S3 smoke test. A green PR alone is not evidence that the production rollout completed.

`/health/ready` checks database connectivity, mapped catalog columns, guest cutover markers and the episode FULLTEXT index. It accepts both nullable and required playback columns. `/health/live` checks process liveness only. Railway health checks gate activation. Use logs and the migration verification evidence to investigate a readiness failure.

## Public episode catalog schema rollout

For this release, use `database/mysql/cafedebugdb/migrations/production/README.md` from the approved [devstack revision](https://github.com/JessicaNathany/local-devstack/pull/42) for **every** production catalog, including complete media. Keep playback nullable through guest verification. The standalone strict 001 script and local setup are incompatible with this cutover sequence.

1. Before merging, rehearse the exact migration, backend, web and admin revisions on a restored copy. Verify recovery, the time and disk budget for write-blocking FULLTEXT rebuilds, branch protection and required checks. Hold automatic deployments from `main` for both application repositories or delay their merges until the schema is verified. Keep traffic in maintenance mode through validation.
2. In the approved window, pause all writers including counters, verify a frozen backup by restoring it, and follow the guarded phases in order. Run `expand`, `backfill`, `defer`, `versions`, `guest-tables` and `import`. Compare repeated imports and export the protected guest map. Drain all legacy readers before `cutover`. Run `verify` immediately, before any edits. Stop on any failed gate.
3. Only after verification, release the approved backend, then the matching web and admin builds. Confirm deployed revisions, purge caches across instances and downstream, and check readiness. Keep the runbook's data and constraint checks as release evidence.
4. Smoke-test public and authenticated reads, guest order, canonical redirects, category filters and accent-insensitive search. On the restore, test missing URL, missing duration and both missing, unrelated edits preserving known values, and creation requiring a direct audio URL and positive duration. Verify playback works with a URL alone and unavailable audio leaves pages readable. Repeat applicable checks behind maintenance mode using approved test data. Reopen traffic and writes and restore normal deployment triggers only after checks pass.

Use the guarded `require` phase in a later approved window with a fresh verified backup, paused writers and a complete matching media manifest. Historical gaps can remain until then.

## Rollback

**Guest cutover exception.** After removal of the legacy guest columns the previous backend cannot serve this schema. Keep traffic drained and writers paused on failure. Preserve the latest snapshot and protected ID map, restore the verified backup to a separate copy and follow the migration runbook's recovery procedure. Reconcile later edits, ordered credits, versions, media and counters before routing to compatible builds. Never flatten panels into a single guest. See the [cutover decision](docs/adr/0002-guest-catalog-cutover.md).

For schema-compatible releases, use the Railway service deployment history to roll back to a previously successful deployment. Record its commit SHA and deployment ID, verify readiness, and confirm the public endpoint. If the previous deployment is outside Railway's rollback retention, revert the faulty commit through a reviewed PR and let CI and autodeploy run normally.

Application rollback does not roll back database data, schema, or objects uploaded to S3. Delete any disposable smoke-test object before recording the rollout as complete. The repository currently defines no EF migration implementation or startup migration execution. Do not add a `dotnet ef database update` pre-deploy command: the runtime image does not include an EF migration toolchain. Schema changes need a separately reviewed migration plan.

## Legacy infrastructure

[Historical EC2 deployment instructions](docs/legacy-ec2-deployment.md), `docker-compose.yml`, `Caddyfile`, and `scripts/deploy.sh` remain as legacy reference. `docker-compose.local.yml` remains available for local development. They are not used by Railway production.

Retiring the workflows does not delete EC2 resources, credentials, or existing Docker Hub/GHCR images. Decommissioning those resources is separate work.

## References

- [Railway GitHub autodeploy and Wait for CI](https://docs.railway.com/deployments/github-autodeploys)
- [Railway health checks](https://docs.railway.com/deployments/healthchecks)
- [Coverlet collector usage](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md)
