# Implementation plan: Content consolidation

Status: Phases 2–4, demo retirement, and signup compatibility correction are implemented locally. The portal remains unchanged; legacy signup/profile/write contracts coexist with canonical APIs. No retained environment was migrated/deployed. Phase 5 owns API-first rollout/recovery and deferred cleanup; phase 6 owns remaining old-content contraction.

Source: [Draft specification](../spec/SPEC-content-consolidation.md). **First review target: [content model and endpoint contract](../spec/content-api-contract.md).** Tasks: [checklist](todo.md).

## Revised approach

Create one persisted model and common management service, exposed through a new `/content` API. Keep `/news`, `/events`, and `/release-notes` as compatible adapters over the same service/storage so the backend ships without a frontend deployment.

This supersedes the earlier plan to replace legacy payloads and retire legacy action routes. New API DTOs have `content`, `date`, `status`, and content `type`; legacy DTOs retain their existing fields and meanings, including Release Note `isActive` and Event category `type`. The user resolves category compatibility under Q9: only demos have been used, so legacy Events always project `Demo` in the existing wire format and ignore incoming categories; the new model has no category field/storage.

## Architecture

```text
New /content controller + shared DTOs ───────────┐
Legacy /news controller + preserved DTOs ────────┤
Legacy /events controller + preserved DTOs ──────┼→ shared service → shared repository/model
Legacy /release-notes + preserved DTOs ──────────┘                      + attachments

GET /events/signups → EventSignupService → Member.UserSettings
```

- Adapters translate shapes and legacy operations; they do not duplicate business rules or retain separate content storage. HTTP adapters write shared content. The demo bridge is retired; signup lookup is independent of content storage. Old current-content/history rows remain until phase 6, except for the separately approved guarded DemoRecording drop.
- `/content` creation accepts a validated type; authorize against that type. ID-based operations authorize the stored type. Mixed-type lists must filter by visibility and management permissions.
- New creation defaults to Draft; explicit status selection may publish immediately. New updates handle publication and highlighting without dedicated actions.
- Preserve old `/toggle-active` and News `/highlight` routes and resource links, translating their behavior into shared operations.
- Confirmed legacy creation mapping: News/Events create Published content; Release Notes map existing `isActive` input/defaults to Published/Draft. Preserve existing legacy update semantics; apply the agreed manager-only draft visibility to legacy detail, closing the old Release Note exposure. Omission by an old client must not erase newly added fields it cannot represent.
- `isActive` is a legacy projection of shared status, not another stored flag. Legacy Event categories use the approved constant `Demo` projection and ignore incoming values; category-free shared storage is confirmed.
- One database-enforced highlight spans both APIs. Highlighting requires Published; summaries remain optional. Confirmed Q6: any highlighted type without a non-whitespace summary uses its entire current content as fallback, across existing data and both APIs. Do not copy fallback content into the stored summary or reject/clear summary-less highlights. Passing `Date` does not clear or hide the selection.
- `GET /content/highlighted` reads any highlighted type. Legacy `/news/relevant` stays News-only; unchanged frontend clients are not expected to display new cross-type features until migrated later.
- Keep existing IDs, rich-content strings, attachments, date semantics, and agreed publication/audit backfill. Do not copy revision history into the new model.

## Task sequence and checkpoints

1. **01: Define and review the new content model and `/content` endpoints.** This is the first deliverable, before migration or compatibility implementation. Review field ownership, DTOs, methods, responses, and state semantics in the focused contract; no source/schema work is implied.
2. **Phase 2 — 03–06 and 08–11: Shared model/storage and new API.** Implement domain rules, attachments, the additive new-table migration, and `/content` CRUD/highlight reads. Verify permissions, defaults, PATCH semantics, and PostgreSQL constraints/concurrency. No old-data backfill or legacy route switching in this phase.
3. **Phase 3 — 02 and 12–17: Legacy characterization/adapters.** Capture existing contracts, resolve remaining legacy details, and adapt News/Event/Release Note routes without changing the frontend contract.
4. **Phase 4 — 07 and 18–19: Prepare migration/integration.** Rehearse old-data backfill, move demo creation, and update the seed path, preserving IDs and confirmed state/audit mappings.
5. **Phase 5 — 20: Live rollover/recovery verification.** Use the guaranteed no-write interval, retain old read compatibility, and verify the unchanged frontend and both API surfaces.
6. **Phase 6 — 21–23: Cleanup and final review.** Retire obsolete domain/storage internals and drop old tables only after old-reader retirement; retain legacy HTTP adapters and their tests.

See the task checklist for dependencies and per-task acceptance/verification. Serialize edits to shared service/context/resource-factory files. Independent adapter contract tests can proceed in parallel after interface approval.

## Phase-2 execution result

Implemented Tasks 03–06 and 08–11 against the focused contract, with 48 new tests. Final verification passed: 903 unit/repository/API tests, 19 PostgreSQL integration tests, zero build warnings/errors, full formatting and diff checks. Existing content data/routes were not switched or migrated. This additive code/schema phase has not been deployed and is not the finished consolidation.

## Phase-3 execution result

Implemented Task 02 and Tasks 12–17: pre-change characterization tests, detached legacy projections, and three adapters using the shared service. Legacy creates/read/updates/actions/deletes now share IDs/state/attachments/highlighting with `/content`. Event reconciliation is atomic, and service mutations enforce expected content type under the shared lock. Dedicated Release Note toggle/draft-list permissions remain independent of general update rights.

Final full-suite run passed 930 unit/repository/API tests and 20 PostgreSQL tests, including 28 new phase-3 cases. A temporary removal of the expected-type mutation guard was caught by all three wrong-type regression tests and restored. Existing data, legacy tables, demo writer, and seed CSVs are untouched. The adapters must not be deployed without phase-4 preparation.

## Phase-4 execution result

Implemented Tasks 07, 18, and 19. The one-time backfill preserves current IDs/values/attachments and confirmed publication/audit mappings, converts legacy values explicitly as UTC, and rejects UUID/highlight conflicts without overwriting. Read-only preflight/value-verification SQL and [rollover notes](../docs/content-migration.md) are supplied. Sources/history are not removed.

Demo creation now atomically inserts a Published shared Event with the same demo ID and URL links, without adding Event-management permission requirements to the old demo endpoint. Existing demo update/delete behavior is unchanged. Shared CSVs preserve the 12 old content seeds and 10 links and add Published/Draft Release Note examples; `_order` no longer seeds old content tables.

Verification: 933 unit/repository/API tests and 32 PostgreSQL tests passed (15 new phase-4 cases). A timezone-conversion mutation was caught by both non-UTC tests and restored. A separate disposable pgup rehearsal backfilled populated sources under Pacific/Auckland and confirmed the recorded migration was skipped on retry. Actual retained-data UTC assumptions and environment recovery readiness still require rollout review.

## Follow-up execution: retire DemoRecording and rename event subscriptions

DemoRecording runtime/storage/unused CRUD/obsolete permissions are retired; former Event IDs/links remain canonical. The [compatibility correction](../spec/SPEC-event-signup-compatibility.md) restores `/demos/signups`, legacy `/me` JSON, and legacy settings writes over the same canonical logic as new APIs. Separate canonical settings reads avoid conflicting copied preference blobs. The two portal edits are reverted; no frontend deployment is required.

EF reads both stored names and writes only the canonical preference. Move bulk rename out of startup into `db/operations/rename-event-signups.sql` and run only after old API instances retire. Keep settings writes quiet during mixed-binary rollover, verify this condition before deployment, and then allow either HTTP client contract. Full content/history contraction remains deferred. Compatibility verification passed 947 unit/API/repository and 39 PostgreSQL tests with no failures/skips or build warnings/errors; the current portal tracked diff is empty and its build passes (bundle-size warning).

## Migration and deployment

Confirmed target: migrate live without a planned maintenance window or material interruption. Data/traffic are reported to be small; use proportionate mechanics. The user guarantees no affected-content writes during rollover. Add schema first, run a small transactional backfill during that operational no-write interval, keep old reads working through rollout, and drop obsolete tables only after no old binaries use them. Retaining legacy HTTP APIs does **not** mean retaining their old tables or running old binaries forever.

Confirmed backfill:

- News/Events become Published; Release Note `IsActive` maps true to Published and false to Draft.
- Preserve recorded modifier values; independently fill missing `ModifiedAt`/`ModifiedBy` from creation metadata, documented as fallbacks.
- Preserve titles, content strings, dates, attachment IDs/parents, highlight selection including summary-less items using the confirmed full-content fallback, and release-note IDs used by settings/deep links.

Preflight on approved read-only data checks UUID collisions, date interpretation, missing summaries/metadata, category compatibility, and attachment ownership. Never use the development database-reset service for retained data. Rehearse on populated pre-change and empty seeded disposable databases.

Deployment inspection found migrations run in a new pod's init container (`chart/templates/deployment.yaml`). There is no explicit Deployment strategy, so default rolling behavior can overlap old/new pods even though chart defaults specify one replica (`chart/values.yaml`). Actual environment overrides and migration-runner locking/serialization remain to verify.

The no-write period is an explicit user guarantee, not an assumption inferred from low traffic. Rely on it: no dual-write mechanism, temporary write synchronization, request-blocking feature, or writer-handoff subsystem is planned. Document the operational start/end of rollover; rehearse transactional backfill, migration serialization/retry, old/new read continuity, and normal writes after the new code is serving. Keep transactions/lock waits short and old schemas present for old readers. Destructive drops remain a later separate stage.

History deletion is approved but irreversible without backup. Document/rehearse recovery both before destructive contraction and after new writes; reverting binaries alone does not recover data.

## Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| Legacy contract drifts during consolidation | Characterize before implementation; preserve DTOs, links, actions, defaults, and response semantics; run unchanged-frontend API flow tests. |
| New Draft default makes old creates disappear | Apply confirmed mappings: legacy News/Events Published, legacy Release Notes honor `isActive`; test against default-Draft new creates. |
| Old category round trips differ | Approved exception: always project `Demo` and ignore incoming categories; test the existing wire encoding. No hidden category storage. |
| Old or new highlight has no summary | Confirmed full-content fallback, not a required summary. Test all types/APIs, summary clearing, and content edits; no truncation, generated text, or stored-summary mutation. |
| Global highlight may be another type than legacy News | New cross-type read serves it; old News feed remains type-specific. Verify the resulting legacy frontpage behavior explicitly. |
| Mixed-type `/content` access bypasses per-type permissions | Authorize actual stored/requested types; test readers and managers with different type permissions. |
| Legacy updates erase new fields/attachments | Translate only represented fields, preserving omitted new-only fields; test cross-API updates. |
| Old pod reads during init-container backfill | Preserve old read schemas until pod retirement; verify bounded migration locking and read continuity. Writes are guaranteed absent during rollover. |
| SQLite misses SQL constraints/date/concurrency defects | PostgreSQL integration tests for migration, indexes, cascading, and cross-API highlight concurrency. |

## Approval gates

Q1 is revised and confirmed: new unified API plus compatible legacy APIs, independently releasable from the frontend. Prior removal of legacy actions and permission to break payloads are superseded.

Phase-2 contract details are implemented: PATCH/201/204, string enums, offset-bearing UTC dates, per-type permissions, draft visibility, attachment reconciliation, and highlighted-read summary fallback. Phase 3 applies the previously agreed draft privacy policy consistently (including 404 for ordinary legacy draft detail), retains dedicated action permissions and wire contracts, and verifies shared cross-type highlighting. Q7 now has an implemented explicit-UTC conversion based on legacy EF writes, tested across session timezones; verify real representative authored dates/manual-import history before phase-5 deployment. Q8 is resolved: live/no-maintenance rollover with guaranteed no content writes, a small transactional backfill, old-reader compatibility, and no write-synchronization machinery. Q9 is resolved as constant legacy `Demo`, with incoming categories ignored and no category persistence. Q5 audit fallbacks, Q6 full-content summary fallback, and publication-state migration are confirmed. Review exact new DTOs/routes/methods and this revised task sequence before implementation.
