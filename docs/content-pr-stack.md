# Content consolidation PR stack

These branches are cumulative. Open each PR against the preceding branch (PR 1 targets
`develop`), so review shows only that step. Merge in numerical order. After a normal
merge, retarget the next PR to `develop`. If using squash/rebase merges, first rebase
the remaining stack onto the new `develop` to remove already-merged commits.

| Order | Branch | Review base | Scope |
| --- | --- | --- | --- |
| 1 | `feature/01-content-foundation` | `develop` | Additive schema, domain model and persistence |
| 2 | `feature/02-release-notes-content` | `feature/01-content-foundation` | Shared services and Release Notes cutover |
| 3 | `feature/03-news-content` | `feature/02-release-notes-content` | News cutover and corresponding seeds |
| 4 | `feature/04-events-content` | `feature/03-news-content` | Events/attachments cutover and seeds; temporarily bridge demo-created Events |
| 5 | `feature/05-content-api` | `feature/04-events-content` | New content API and cross-route compatibility tests |
| 6 | `feature/06-retire-demo-recordings` | `feature/05-content-api` | Remove recording CRUD/storage; preserve `/demos/signups` and old preference naming |
| 7 | `feature/07-event-signup-naming` | `feature/06-retire-demo-recordings` | Canonical event signup naming with old route/profile/settings compatibility |

## Deployment boundaries

These changes have not been deployed to any retained environment. The original combined
`20261113120000_backfill-content.sql` is replaced by three per-type migrations. Do not
apply this rewritten migration history to an environment that already ran the original.

PR 1 is additive: existing endpoints continue to read/write the old tables. PRs 2–4
change the authoritative storage for exactly one type each. For **each** cutover:

1. Confirm the agreed no-writes precondition for that type before migrations start.
   For Events, include legacy demo-recording creation, which also creates an Event.
2. Take a backup and run read-only source checks: UUIDs must be unique across the three
   source tables; resolve multiple News highlights and orphan Event attachments.
3. Apply the corresponding transactional migration, then roll out that PR's API.
4. Verify source/target values, IDs, publication states, audit metadata, and (for Events)
   attachments. The aggregate scripts in `db/operations/` become available in PR 4.
   Their comparisons are cutover checks: after writes resume, legacy rows are stale.
5. Retire all old pods before allowing writes for the migrated type to resume.

There is no dual writing. Legacy rows remain for old readers during rollover, but are
no longer authoritative after cutover. Rolling back to old writers after shared-store
writes resume requires data reconciliation; reverting the binary alone is not safe.
Unmigrated types continue using their existing storage. `/content` is not exposed until
all three cutovers are complete. No frontend deployment is required.

PR 6 contains destructive DemoRecording cleanup. Its migration refuses removal if a
recording ID is not represented by an Event in shared storage. Resolve any such rows
before rollout; do not bypass the guard. The signup endpoint remains available.

PR 7 accepts both legacy and canonical preference inputs and can read old stored keys.
`db/operations/rename-event-signups.sql` is optional post-rollout cleanup, not a startup
migration. Run it only after old binaries are retired. `/me` keeps its legacy JSON shape.

## Verification

Use `dotnet test src/SelfService.Tests` against an isolated, migrated and seeded PostgreSQL
database selected by `SS_CONNECTION_STRING`. The existing external-database tests mutate
their database, so recreate it for a clean full-suite run. Content migration/concurrency
tests also use generated schemas and clean those schemas up afterwards.

Focused non-integration check: `dotnet test src/SelfService.Tests --filter 'Category!=Integration'`.
Every PR must build and pass its applicable tests; tests requiring `/content` are introduced
with PR 5 rather than exposing the new API prematurely.
