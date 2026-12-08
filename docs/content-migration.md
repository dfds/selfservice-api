# Content migration preparation and rollover notes

Status: Phase 4, demo retirement, and signup compatibility correction are implemented locally. The current portal remains unchanged. No production migration/deployment has been performed. Review before phase 5: DemoRecording's guarded drop is a destructive exception; bulk preference-key cleanup is deferred until old instances retire, and other content/history removal remains phase 6.

## Artifacts

- `db/migrations/20261112120000_create-content-tables.sql`: additive shared tables/indexes.
- `db/migrations/20261113120000_backfill-content.sql`: one-time transactional copy of current legacy content and attachment rows.
- `db/operations/content-preflight.sql`: read-only source/count/conflict inspection, usable before shared tables exist.
- `db/operations/content-verify.sql`: read-only source-to-target value comparison immediately after backfill, before writes resume.
- `db/seed/ContentItem.csv` / `ContentAttachment.csv`: direct shared seeds. `_order` no longer imports any retired DemoRecording/Event/EventAttachment/NewsItem CSVs; former demo IDs remain shared Events.
- `db/operations/rename-event-signups.sql`: idempotent post-rollout preference-key cleanup, intentionally not a startup migration.
- `db/migrations/20261114121000_remove-demo-recordings.sql`: guarded DemoRecording drop and targeted obsolete-permission removal.

## Preconditions

1. The user guarantees no content writes during rollover. No frontend rollout is required: old/new signup URLs and settings contracts coexist. Keep settings writes quiet while old/new API binaries coexist, because new writes use a canonical key old binaries do not understand; confirm this operational condition rather than assuming the content-only guarantee covers settings. Do not run bulk old-key cleanup until old instances retire. No dual-write/write-blocking subsystem is added.
2. Legacy `timestamp` values represent UTC-normalized values. This matches the old EF `ForceUtc` write converter (`ToUniversalTime`), Event normalization, and normal application write paths. Backfill uses explicit `AT TIME ZONE 'UTC'`, never the connection/server's local timezone.
3. **Production values have not been inspected by the agent.** Check representative legacy dates against known authored values before deployment, especially if manual SQL/imports bypassed the application. If a source used local wall time, stop and agree a correction; changing the database session timezone will not fix this migration.
4. Review a restorable backup and the known source/target counts. Do not use the development Compose `LOCAL_DEVELOPMENT=1` service against retained data: it drops/recreates its database.
5. Resolve source UUID collisions, existing target IDs, attachment ID collisions/orphans, or competing highlights. The migration refuses these rather than overwriting or guessing a new ID/selection.

## Data mapping

| Source | Shared mapping |
| --- | --- |
| NewsItem | Same ID/title/body/date/summary/highlight; Published. Preserve ModifiedAt if present, otherwise CreatedAt. Modifier identity falls back to CreatedBy because old News did not store it. |
| Event | Same ID/title/description/occurrence date/creation attribution; Published, no highlight/summary. Modifier fields fall back to creation fields. Event category is not stored; legacy API projects Demo. |
| ReleaseNote | Same ID/title/content/release date/creation attribution; IsActive maps to Published/Draft. Preserve modifier fields independently, filling missing/blank identity from creator and missing timestamp from creation time. No Version/history import. |
| EventAttachment | Same ID, parent Event ID, URL, attachment type, optional description, and creation time. Parent becomes ContentItemId. |

Dates/creation/modification timestamps are converted as explicit UTC instants. News calendar-day expiry, exact Event comparisons, release ordering, full-content highlight fallback, and stable release IDs remain unchanged by the copy. The content copy does not rewrite member settings. The deferred signup cleanup later renames only `signedUpForDemos` to `signedUpForEvents`, preserving explicit canonical values (including false) and all other JSON/SeenReleaseNoteIds. New code reads either stored key without rewriting on read; HTTP adapters keep legacy profile/write names stable.

Copy from current Event rows, **not DemoRecording again**: the historical migration already created those Events. The user later retired `/demos` CRUD and the phase-4 bridge. The guarded drop requires every old demo ID to exist as shared Event content; otherwise it stops for reconciliation. Current Event/content records are canonical: it does not overwrite them with divergent duplicate DemoRecording metadata.

## What the content backfill does not do

- No UPDATE/DELETE of old current-content rows, old attachments, or history.
- No ID regeneration, content transformation, generated/truncated summary, or silent conflict resolution.
- No overwrite of pre-existing target rows, even if a colliding row appears identical.
- The content backfill itself has no drops, role grants, frontend deployment, or live synchronization. The separately approved follow-up drops only DemoRecording after its representation guard and removes three obsolete system-admin demo grants; other current-content/history tables are retained.

The body is one `DO` statement, so a late attachment/constraint failure rolls back the content inserts too. pgup wraps pending migrations and their recorded markers in one transaction, takes an exclusive lock on its migration table, and skips already-recorded scripts. It was inspected in the project's `dfdsdk/pgup:v0.0.1`-based image. Do not rewrite applied migration files.

Raw re-execution of the backfill after success intentionally fails on target-ID collisions. Retry through the normal runner, which skips the recorded migration. A failed transactional application leaves no partial target rows/recorded success and can be retried after resolving the reported problem.

The backfill sets a five-second lock timeout for its operations; this does not change the runner's earlier migration-table lock behavior. The dataset is small and old API reads keep using intact old tables while new pods initialize.

## Phase-5 sequence (review before executing)

Configure PostgreSQL `PGHOST`, `PGPORT`, `PGDATABASE`, `PGUSER`, and credentials using the environment's approved mechanism. The commands below are operator preparation examples, **not actions already taken against production**. Do not pass a .NET/Npgsql connection string directly to psql.

1. Inspect source data and conflicts:

   ```bash
   psql --set ON_ERROR_STOP=1 --file=db/operations/content-preflight.sql
   ```

   Cross-source IDs/orphan query results must be empty; target collision notices must report zero and combined highlights at most one. Non-Demo source categories are discarded under the approved Demo projection, not converted into content types. Verify the UTC precondition using known records.

2. Take and verify a protected backup. Choose a new approved file path before running:

   ```bash
   : "${CONTENT_BACKUP_FILE:?Set an approved backup file path}"
   test ! -e "$CONTENT_BACKUP_FILE"
   umask 077
   pg_dump --format=custom --file="$CONTENT_BACKUP_FILE"
   pg_restore --list "$CONTENT_BACKUP_FILE" >/dev/null
   ```

   Listing checks archive readability, not restore correctness. Rehearse restore into a separate disposable database under the environment's recovery procedure before the real rollout.

3. Establish the content no-write interval and confirm quiet settings writes during mixed-binary rollover. Roll out migration/API images without changing the portal. New init containers run the content migrations and guarded unused-DemoRecording retirement, but do not bulk-rename preference keys. Old content tables and existing legacy preference keys remain readable by old instances. New instances support both signup URLs, legacy `/me` JSON, canonical `GET /me/settings`, and either write alias. Verify readiness/rollout overrides and all old instances' retirement.

4. Before writes resume, compare all migrated values and attachment links:

   ```bash
   psql --set ON_ERROR_STOP=1 --file=db/operations/content-verify.sql
   ```

   Both mismatch counts, orphan attachments, and draft highlights must be zero. Confirm the selected highlight and type/state counts, sample current dates/IDs, and unchanged frontend/new-content reads. Extra new-only rows are allowed; the comparison checks the source subset, not naive equality of total table counts. These reports are intended for the immediate post-backfill no-write interval, not after normal edits diverge from frozen legacy rows.

5. After all old API instances retire, run the reviewed preference cleanup while settings writes are quiet:

   ```bash
   psql --set ON_ERROR_STOP=1 --file=db/operations/rename-event-signups.sql
   ```

   It is idempotent and can be deferred to another quiet period; new code can read legacy rows until then. Do not run it during old/new binary overlap. Smoke-test the unchanged portal, both signup self links/admin access, `/me` legacy preference, canonical `/me/settings`, old/new opt-in and opt-out writes, content CRUD/actions/highlighting/attachments, and 404 for unused `/demos` recording CRUD. Resume writes when checks pass; no frontend deployment is needed. Phase 5 owns actual release/recovery approval.

6. Drop obsolete tables/history only in the later phase-6 contract deployment, after old readers are retired and recovery constraints are reviewed.

## Rollback boundaries

- Failed pending startup migrations roll back automatically. They preserve core old content tables and no longer bulk-rename signup preferences, but they do drop unused DemoRecording after its representation guard. Restoring that unused CRUD storage, if required by a full binary rollback, needs reviewed backup/schema recovery.
- Canonical settings writes and post-rollout key cleanup create data old binaries do not understand. Any rollback after those writes must account for preference data as well as images. The cleanup is a separate operation and does not roll back an already successful content migration.
- Do not blindly resume old writes after such a rollback and then redeploy unchanged: the recorded migration will be skipped and shared data would be stale. Keep content writes paused until the retry/reconciliation strategy is reviewed.
- Once writes resume against shared storage, frozen old rows are no longer a complete rollback source. Reverting application images alone loses visibility of new edits. Use a reviewed forward fix or backup/reconciliation procedure; no automatic destructive down script is supplied.
- Do not delete canonical shared content as a rollback shortcut. The guarded DemoRecording retirement preserves shared Events/links but is destructive for duplicate old storage; restoring that old storage requires the reviewed backup if needed. Other old-content/history deletion remains phase 6.

## Rehearsal evidence

- PostgreSQL tests use isolated generated schemas for populated legacy upgrades, preserving rich text, UUIDs, attachment links, UTC instants, summaries/highlights, publication mapping, and independent metadata fallbacks; old tables/history remain readable.
- Conversion is tested with UTC, Pacific/Auckland, and America/New_York session timezones, including DST-boundary timestamps.
- Conflicting source/target/attachment IDs and competing highlights fail safely; an invalid attachment type fails after the content INSERT and still rolls back everything, followed by a successful corrected retry.
- Read-only preflight works before expansion; post-copy comparison reports zero mismatches.
- Fresh-image migrations/seeding populate 14 shared items (9 Events, 3 News, 2 Release Notes) and 10 links. The follow-up removes DemoRecording, while the two former demo IDs still resolve through content/events APIs. The 12 existing content seeds and all 10 attachment seeds retain their original IDs/text/URLs/dates.
- An additional disposable Compose rehearsal exercised the actual pgup runner with populated legacy News/Event/Release Note rows under Pacific/Auckland. It copied the three items and one attachment into the existing seeds, retained old rows, and recorded the migration once; the next runner invocation skipped it with counts unchanged.
- The retirement/preference tests additionally verify opt-in/opt-out preservation, canonical-key precedence, other JSON settings, malformed preference refusal, represented-demo guards, and preservation of shared content/links/unrelated permissions. Obsolete recording/bridge tests are replaced by removal/consent tests as documented in the [delta](../spec/SPEC-retire-demo-recordings.md).
- No retained environment was connected and no real backup/deployment was performed. Destructive SQL was exercised only in disposable tests. Actual UTC assumptions, quiet settings writes during mixed-binary rollover, deferred cleanup timing, and recovery readiness still need deployment review. No frontend update is a rollout prerequisite.

## Sources

- [PostgreSQL AT TIME ZONE](https://www.postgresql.org/docs/current/functions-datetime.html#FUNCTIONS-DATETIME-ZONECONVERT)
- [PostgreSQL transactions](https://www.postgresql.org/docs/current/tutorial-transactions.html)
- [Npgsql date/time mapping](https://www.npgsql.org/doc/types/datetime.html)
- Local runtime evidence: old `Converters/ForceUtc.cs`, `chart/templates/deployment.yaml`, and the inspected pgup image entrypoint.
