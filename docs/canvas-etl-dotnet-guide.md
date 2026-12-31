# How the Canvas ETL Works in .NET

This guide explains the implementation of Olympia Student 360's Canvas ETL. It focuses on the
runtime flow, the responsibilities of each .NET component, the three synchronization modes, and
what happens when a run succeeds or fails.

For the exact Canvas-field-to-database-column mappings, see
[`canvas-etl-simple-guide.md`](canvas-etl-simple-guide.md).

## Short version

```text
GitHub Actions or a local terminal
  -> runs the OlympiaStudent360.CanvasEtl console application
  -> console validates its mode and configuration
  -> console reads the current MySQL watermark
  -> console calls the Canvas APIs and follows every pagination link
  -> console validates, links, and upserts the returned Canvas records into MySQL
  -> console commits the completed run and advances the watermark
  -> completed run triggers a report aggregate rebuild
  -> console exits 0 on success or non-zero on failure
```

The GitHub runner connects directly to MySQL/RDS. It needs the Canvas token and the database
connection, but a multi-hour import does not depend on an API request remaining open. The API
also exposes an optional authenticated `POST /api/canvas-sync` path using the same importer.

## The two .NET applications

### 1. `OlympiaStudent360.CanvasEtl`

This is a small command-line application. Its entry point is
`backend/OlympiaStudent360.CanvasEtl/Program.cs`.

It is responsible for:

1. Reading the requested mode: `--sync-all`, `--incremental`, or `--reconcile-days=N`.
2. Rejecting invalid argument combinations.
3. Reading Canvas and database configuration from .NET user secrets or environment variables.
4. Selecting the configured Canvas enrollment-term IDs for the requested mode.
5. Running `CanvasDirectImportRunner` to synchronize directly with Canvas and MySQL.
6. Returning exit code `0` on success, `1` on failure, or `2` when cancelled.

The CLI also supports `--rebuild-dashboard-aggregates-only` for an operational report rebuild
without calling Canvas.

### 2. `OlympiaStudent360.Api`

The backend exposes `backend/OlympiaStudent360.Api/Controllers/CanvasSyncController.cs` as an
optional HTTP entry point for the same synchronization logic.

The backend project compiles the following ETL implementation files from the ETL folder:

- `CanvasApiClient.cs`
- `CanvasDtos.cs`
- `CanvasEtlOptions.cs`
- `CanvasSyncService.cs`

The console and backend share the Canvas request models, importer, and database entities.

## Authentication and network boundary

The optional HTTP endpoint accepts two private headers:

```text
X-Olympia-Sync-Key: shared ETL/backend secret
X-Canvas-Access-Token: Canvas API access token
```

The backend compares the sync key using a fixed-time comparison. The endpoint rejects missing or
incorrect credentials before starting the ETL. The Canvas URL must use HTTPS, except for a
loopback URL during local testing. The scheduled CLI does not use these headers.

Neither credential should be committed or printed. The GitHub CLI workflow gets its Canvas token
from the `production` environment secrets and its database connection from a secret or App Runner
configuration. Local CLI configuration can come from .NET user secrets.

## What happens at the beginning of a run

The direct runner or optional HTTP endpoint performs these steps before contacting Canvas:

1. Validates the mode, enrollment-term IDs, overlap, and reconciliation window.
2. Applies pending Entity Framework migrations.
3. Captures the current UTC time as the candidate watermark.
4. Loads or creates the `CanvasSyncStates` row for the Canvas host and account.
5. Refuses an incremental run when no successful watermark exists.
6. Calculates the submission cutoff for incremental or reconciliation mode.
7. Records the run as `running`.

The candidate watermark is captured at the **start** of the run. This prevents records changed
while a long synchronization is running from falling into a gap between runs.

## The three synchronization modes

### `--sync-all`

Purpose: manually load or repair the complete configured academic scope.

- Uses `Canvas:SyncAllEnrollmentTermIds`.
- The production workflow includes every configured Canvas term covering academic years
  2025-2026 and 2026-2027: `227-232` and `333-340`.
- Includes available and completed courses.
- Does not apply a submission date cutoff.
- Reads every submission returned for those courses.
- Establishes or replaces the successful watermark after completion.

It is safe to run `sync-all` again because records are upserted by stable Canvas identities.

### `--incremental`

Purpose: perform the normal daily synchronization.

- Uses `Canvas:EnrollmentTermIds` supplied through `CANVAS_ENROLLMENT_TERM_IDS` in GitHub.
- Requires an existing successful watermark.
- Calculates `since = last successful watermark - overlap`.
- The production overlap is currently 120 minutes.
- Limits the course query to the configured active academic terms.
- Retrieves submissions changed in the overlapping window.
- Fully refreshes assignments, grading periods, enrollments, and enrollment-grade totals for the
  selected courses because Canvas does not provide one universal updated-after filter for them.

Incremental submission responses are partial, so an incremental run never deletes an older
submission merely because it was absent from that partial response.

The daily sync also re-reads published HS1, HS2, HS3 and GPA assignments for the current roster using
`assignment_ids[]` without a date cutoff. This recovers older marks when a student becomes
eligible after grading. The import merges duplicates by submission ID. A full sync already
reads all assignments and skips the additional requests.

### `--reconcile-days=N`

Purpose: catch late grading corrections and other changes that arrive outside the daily overlap.

- Accepts a window from 1 through 90 days.
- The workflow currently uses 30 days.
- Uses the union of the historical and current configured term IDs.
- Includes completed courses.
- Uses `now - N days` as the submission cutoff.

The reconciliation workflow is available by manual dispatch. Its weekly schedule is currently
commented out.

## Canvas API reads

The importer uses `CanvasApiClient` to call:

```text
GET /api/v1/accounts/:account_id/users?enrollment_type=student
GET /api/v1/accounts/:account_id/courses?include[]=term
GET /api/v1/courses/:course_id/assignment_groups
GET /api/v1/courses/:course_id/assignments
GET /api/v1/courses/:course_id/grading_periods
GET /api/v1/courses/:course_id/enrollments
GET /api/v1/courses/:course_id/enrollments?grading_period_id=:id
GET /api/v1/courses/:course_id/students/submissions
```

For incremental and reconciliation submissions, Canvas requires two separate queries:

```text
submitted_since=<cutoff>
graded_since=<cutoff>
```

The ETL merges and deduplicates those responses. This captures both a newly submitted attempt and
a newly graded or regraded older attempt.

## Pagination, throttling, and parallelism

Canvas list endpoints are paginated. `CanvasApiClient` reads the HTTP `Link` header and follows the
`rel="next"` URL until no next page remains.

For security, every pagination URL must have the same scheme, host, and port as the configured
Canvas origin. A pagination link to another origin stops the run.

Transient timeouts, HTTP `429`, and server errors are retried up to six attempts. The client honors
Canvas `Retry-After` when present and otherwise uses exponential backoff.

The ETL avoids sending an unlimited burst of requests:

- Daily runs process courses in batches of 4.
- Full and reconciliation runs process courses in batches of 8.
- Within one course, independent assignment, group, grading-period, enrollment, and submission
  requests run concurrently.
- A shared HTTP limit caps all endpoints and pages at 8 requests, configurable through
  `Canvas__MaxConcurrentRequests` (1–16). Throttling pauses the shared client before it retries,
  rather than letting each course independently issue another burst.

Incremental database reads seek only the incoming submission IDs. Older facts remain intact;
only a full, authoritative response can prune missing submissions. Unchanged warehouse records
are not rewritten merely to update a polling timestamp. Logs separate Canvas fetch time,
database write time, request/retry counts, and the report publication phases.

Canvas GitHub workflows share the `canvas-production-sync` concurrency group, so two production
Canvas syncs do not run at the same time.

## Student identity linking

Canvas is not allowed to overwrite official SIS student identity or demographics.

The ETL reads Canvas account users only for their Canvas user ID and `sis_user_id`. It then:

1. Looks for an existing SIS-owned `StudentProfile` with the same `SISUserId`.
2. Stores the Canvas user ID as a cross-reference when the match is unambiguous.
3. Links enrollments, score facts, and submissions to that existing profile.
4. When enabled, creates a minimal fallback profile keyed and displayed by the exact Canvas
   `sis_user_id` (or an explicit `canvas-user-ID` key when Canvas has no SIS ID).

A later run relinks unmatched historical facts after SIS data becomes available. Conflicting Canvas
and SIS identities stop the run instead of guessing or merging students incorrectly.

The ETL does not copy Canvas names, homerooms, campuses, or demographics into SIS-owned fields. It
stores `CanvasGradeLevel` separately, derived only from an explicit Canvas grade-account ancestor;
official SIS `GradeLevel` remains distinct and takes precedence in reporting.

## Validation and transformation

The ETL validates structure and relationships but does not redefine Canvas values.

Examples:

- Canvas IDs remain the upsert identities for courses, assignments, enrollments, and submissions.
- `current_score`, `final_score`, and the two override-score locations remain separate.
- `final_score=0` is preserved as zero and is not converted to null.
- Submission status flags and timestamps are copied directly.
- Assignment-group names come from the Canvas assignment-groups API.
- A submission without a Canvas submission ID is skipped rather than assigned a fake Canvas ID.
- The ETL does not replace course names with inferred subjects, years, semesters, or grade levels.

The only generated score identifier is `WarehouseScoreFactId`. Canvas enrollment grade objects do
not have their own Canvas ID, so the ETL deterministically creates a warehouse-only key from the
Canvas enrollment and grading-period identity. It is explicitly named as warehouse metadata and is
never presented as a Canvas ID.

### Transcript reporting after the ETL

Transcript subject grouping runs downstream from the ETL. It leaves the exact Canvas course ID, SIS
course ID, course code, and name untouched, then resolves a separate Student 360-owned canonical
reporting subject. Resolution priority is explicit Canvas course ID, SIS course ID, configured course
code, controlled bilingual alias, and finally a per-Canvas-course unmapped fallback.

The unmapped identity includes the Canvas course ID, so unknown courses never merge with one another.
Both grade and student transcripts continue to show original Canvas course names as the source detail
behind a canonical subject. See `canvas-etl-simple-guide.md` for the `TranscriptSubjects`
configuration examples and the complete reporting contract.

## Upserts and transactions

Each course is saved in its own MySQL transaction.

Before processing courses, `CanvasSyncService` upserts the Canvas account hierarchy and Canvas user
directory. For a course, it then:

1. Inserts or updates `CanvasCourses` by `CanvasCourseId`.
2. Inserts or updates `CanvasCourseSections` by `CanvasSectionId`.
3. Inserts or updates `CanvasAssignments` by `CanvasAssignmentId`.
4. Inserts or updates `CanvasEnrollments` by `CanvasEnrollmentId`, including exact section membership.
5. Inserts or updates overall and grading-period rows in `CanvasCourseScores`.
6. Inserts or updates `CanvasSubmissions` by `CanvasSubmissionId`.
7. Removes stale authoritative children when the current response is complete.
8. Commits the course transaction.

Assignments, enrollments, and score totals are fully read for a selected course, so missing rows can
be removed. Submissions are pruned only during an unbounded full response; they are not pruned from
incremental or reconciliation responses.

Courses Canvas explicitly returns with `workflow_state=deleted` are removed with their dependent
Canvas records.

The whole run is not one giant database transaction. If course 20 fails after courses 1 through 19
were committed, those successful upserts remain. This is intentional: course-sized transactions
avoid holding a database transaction open for a multi-hour historical load. Because the failed run
does not advance the watermark and all writes are idempotent upserts, the next run safely processes
the window again.

## Watermark success and failure rules

The watermark advances only after all selected courses have completed successfully.

On success, the runner records:

- `LastSuccessfulWatermarkUtc = candidate watermark captured at start`
- completion time
- run mode
- status `completed`

That committed `CanvasSyncRun` completion triggers the dashboard and leadership report aggregate
refresh in the ETL process. Production API backfills are disabled by default because App Runner
throttles idle CPU: a background rebuild can hold an open transaction and block the next import.
On an always-on host, set `Canvas__EnableApiReportBackfill=true` to enable the API retry worker;
it remains enabled by default in development. To retry a failed refresh independently, run the
ETL with `--refresh-dashboard-aggregates-only` and the production database connection. This
consumes pending course invalidations and does not download Canvas again or force all history
to rebuild. The daily workflow's manual dispatch also offers `mode: reports-only`. Reserve
`--rebuild-dashboard-aggregates-only` for an intentional full rebuild. The
aggregate build marker records the last completed run included in the summaries. The report
tables are swapped in one transaction, so a
failed refresh leaves the previous completed snapshot in place.

Normal refreshes replace only affected courses, using parameterized batches and the composite
score-point join index. A compatible existing snapshot is adopted on deployment. Initial builds,
academic-period configuration changes, and imports from an older version without change
tracking still require a full refresh; all school years remain available.

Report retries use their own fresh contexts after the import commits and releases its warehouse
lock. If materialization still fails, the CLI exits with an error and a repair command while
keeping the completed import and watermark; it does not reimport successful courses.

On import failure, the runner records:

- completion time
- status `failed`
- a bounded error message

It does **not** update `LastSuccessfulWatermarkUtc`. The next daily run therefore starts from the
previous successful watermark, including the configured overlap, and safely retries the missed
window.

Transient MySQL connection failures, timeouts, and deadlocks are retried up to three times
with bounded exponential backoff. Each attempt uses a fresh DbContext and reacquires the
warehouse lock before replaying the idempotent import. Statements inside a transaction or
an explicitly opened lock-owning session are never retried individually. Permanent SQL,
configuration, and authentication errors fail immediately; cancellation stops retries.
Failure logging preserves the original exception and its inner cause even if recording
the failed run or releasing a lock also fails. A session whose lock cannot be released is
discarded from the connection pool.

Warehouse lock acquisition waits at most five minutes per attempt, logs the blocking MySQL
session and elapsed wait every 30 seconds, and honors cancellation. Each failed attempt logs its
exception immediately before any retry. Course-batch and report-build progress logs distinguish
Canvas reads, warehouse lock waits, and report materialization from a stalled process.

Course writes link enrollments, scores, and submissions to SIS profiles by foreign-key ID only.
The cross-course student lookup contains scalar identities, not cached EF entities: reattaching
detached profile objects after clearing the tracker can issue unintended demographic updates
and deadlock against the risk-report builder's student foreign-key locks. SIS fields remain
untouched during course saves; Canvas identity linking and derived grade updates are separate.

The API uses the same policy for ordinary database queries and saves, and retries startup
migration/seeding with a fresh service scope after a transient failure. Run the regression
checks with `dotnet test backend/OlympiaStudent360.Tests`; setting `OLYMPIA_TEST_MYSQL` to
an isolated MySQL server also runs integration tests that create and drop temporary databases.

## Replace mode

`--replace` is optional and destructive. It is accepted only together with `--sync-all`:

```bash
dotnet run --project backend/OlympiaStudent360.CanvasEtl/OlympiaStudent360.CanvasEtl.csproj -- --sync-all --replace
```

It deletes the existing Canvas warehouse rows before reloading the configured full scope. A later
failure can therefore leave a partially reloaded warehouse until the command is rerun successfully.
Do not use it for a normal repair; a regular `--sync-all` already upserts and reconciles historical
data.

## GitHub workflows

| Workflow | Trigger | .NET mode | Scope |
|---|---|---|---|
| `backend/sql/export-local-canvas-for-rds.sh` | Local command, followed by MySQL Workbench | Idempotent SQL transfer | Verified local Canvas warehouse plus its successful watermark |
| `.github/workflows/sync-canvas.yml` | Daily at 17:00 Asia/Ho_Chi_Minh, plus manual dispatch | `--incremental` | Current configured terms since watermark minus overlap |
| `.github/workflows/reconcile-canvas.yml` | Manual; weekly schedule template is currently commented | `--reconcile-days=30` | Historical and current configured terms for the previous 30 days |

After a successful local ETL, generate the transfer with:

```bash
backend/sql/export-local-canvas-for-rds.sh
```

The generated SQL is stored under `backend/sql/generated/`, permissioned to the local user, and
intentionally ignored by Git because it contains private Canvas data. It stages the local snapshot,
upserts by stable Canvas identity, omits local auto-increment and `StudentProfileId` values, relinks
students against the target database, and advances the transferred watermark only after merge
guards pass. It intentionally does not delete rows from RDS.

Run it with MySQL Workbench's **File > Run SQL Script** command rather than opening the large file in
an editor tab. Once it succeeds, normal imports use the transferred
`CanvasSyncStates.LastSuccessfulWatermarkUtc`; the one-time GitHub full-sync workflow is not
retained.

GitHub treats a non-zero console exit code as a failed job. The workflow log includes the CLI's
final record counts but should never include either secret.

## Required configuration

### Semester gradebook publication

The same report transaction publishes `CanvasSemesterGrades` and the version 10 build marker.
The first refresh upgrades a compatible version 7–9 warehouse without rebuilding its dashboard
history. Backend deployment runs the report-only refresh after migrations. A fresh warehouse
needs a completed Canvas import first. Before the first snapshot the summary returns HTTP 503.
For a missed refresh, run **Sync Canvas data → reports-only** without importing Canvas again.

Subsequent imports replace changed courses, including removals. A change in reporting dates or
an import without change tracking triggers a full refresh. Unchanged imports advance the sync
cursor without rewriting marks. If publication fails, the previous snapshot and pending changes
survive together. The same transaction publishes indexed assignment rows and status counts by
student, course, year and term. Filtered counts use the assignment snapshot. The page and
Excel request the same build ID and reject a stale export. Filter options use a scoped
three-minute cache keyed by build ID.

Semester and Excel include HS1.1–HS1.5, unnumbered HS1 when present, HS2, HS3 and the
transcript average. A semester label such as HK1-HS1.3 takes precedence over the individual
due date. Week and month still require a due date. Published, linked submissions remain
visible in detail even when excluded from the final grade. Group scores use earned points
divided by possible points for graded, non-excused work included in grades. A zero score
counts and a missing score stays blank. Canvas assignment group rules (drop lowest, drop highest, never drop) are imported on
the next Canvas data sync and applied within each student/course/group before pooling points.
A graded submission that is resubmitted retains its prior numeric score while it has a grading
timestamp. The date-independent reread takes precedence over partial responses, including
cleared and excused marks. The transcript
average retains its course weighting and overrides.

Deployment builds both reports from the last successful warehouse import. To recover
historical grades missing in the warehouse, run **Sync Canvas data → incremental** for the
current-year roster and check the import log for unmatched grades and unmapped groups.
The semester report shows both source sync completion and report preparation times.
A reports-only refresh cannot obtain missing submissions. For the ICT example, compare
HK1-HS1.1 through HS1.3, HS2 and HS3 against 100%, 75%, 89.47%, 90%, 90% respectively.
Check the semester average against the transcript separately.

### GitHub production environment

```text
Secrets:
CANVAS_ACCESS_TOKEN
AWS_DEPLOY_ROLE_ARN
OLYMPIA_RDS_CONNECTION_STRING (optional direct override)

Variables:
AWS_REGION
APP_RUNNER_SERVICE_ARN
CANVAS_BASE_URL (optional; defaults to Olympia's Canvas host)
CANVAS_ACCOUNT_ID (optional; defaults to Olympia's root account 1)
```

When `OLYMPIA_RDS_CONNECTION_STRING` is absent, the workflow assumes `AWS_DEPLOY_ROLE_ARN` and
reads `ConnectionStrings__DefaultConnection` from the deployed App Runner service. The role must
retain the same `apprunner:DescribeService` permission used by backend deployment and, when App
Runner references a secret instead of a literal runtime variable, read access to that secret.

The deployed backend separately requires these values for its optional HTTP sync endpoint:

```text
CanvasSync__ApiKey
ConnectionStrings__DefaultConnection
```

Any caller of that endpoint must send a key matching `CanvasSync__ApiKey`; the GitHub workflows use
the direct ETL path and do not depend on an HTTP request remaining open.

### Local execution

After configuring the user secrets described in the project README, run one of:

```bash
# Complete configured scope since September 2025
dotnet run --project backend/OlympiaStudent360.CanvasEtl/OlympiaStudent360.CanvasEtl.csproj -- --sync-all

# Daily watermark-driven behavior
dotnet run --project backend/OlympiaStudent360.CanvasEtl/OlympiaStudent360.CanvasEtl.csproj -- --incremental

# Reload the previous 30 days
dotnet run --project backend/OlympiaStudent360.CanvasEtl/OlympiaStudent360.CanvasEtl.csproj -- --reconcile-days=30
```

If no mode is supplied, the console defaults to incremental mode.

## Common failures

| Symptom | Meaning |
|---|---|
| HTTP `401` from the optional sync endpoint | The ETL sync key does not match the backend configuration |
| Incremental mode refuses to start | No successful watermark exists; run `--sync-all` first |
| “Canvas returned no courses” | Incorrect account/term IDs, insufficient Canvas permissions, or an unexpectedly empty scope |
| “Canvas returned no students” | The token cannot read account users or the account selection is wrong |
| Canvas HTTP `401`/`403` | Invalid token or missing Canvas API permissions |
| Identity conflict | Canvas user ID and `sis_user_id` point to different SIS profiles; resolve the source data before rerunning |
| Job timeout | The selected full scope is too large for the workflow timeout or Canvas is heavily throttling requests |

Do not bypass empty-data or identity-conflict guards merely to make a job green. They exist to stop a
bad configuration from deleting, mislinking, or misreporting warehouse data.

## Code map

| File | Responsibility |
|---|---|
| `backend/OlympiaStudent360.CanvasEtl/Program.cs` | CLI modes, configuration, direct import, process exit code |
| `backend/OlympiaStudent360.Api/CanvasSync/CanvasDirectImportRunner.cs` | Direct import run status and watermark |
| `backend/OlympiaStudent360.Api/Controllers/CanvasSyncController.cs` | Optional HTTP authentication, run status, and watermark |
| `backend/OlympiaStudent360.CanvasEtl/CanvasApiClient.cs` | Canvas requests, pagination, retry/backoff, incremental submission filters |
| `backend/OlympiaStudent360.CanvasEtl/CanvasDtos.cs` | Exact JSON fields read from Canvas |
| `backend/OlympiaStudent360.CanvasEtl/CanvasSyncService.cs` | Identity linking, validation, course transactions, upserts, pruning |
| `backend/OlympiaStudent360.Api/Core/Services/CanvasReportBackfillWorker.cs` | Retry pending Canvas report aggregate builds |
| `backend/OlympiaStudent360.Api/Core/Services/CanvasDashboardAggregateService.cs` | Transactional dashboard and leadership report materialization |
| `backend/OlympiaStudent360.CanvasEtl/CanvasEtlOptions.cs` | Configuration parsing and safety validation |
| `backend/OlympiaStudent360.Api/Core/Services/TranscriptSubjectResolver.cs` | Reporting-only canonical subject resolution with per-course unmapped fallback |
| `backend/OlympiaStudent360.Api/Data/AppDbContext.cs` | MySQL relationships, constraints, and indexes |
