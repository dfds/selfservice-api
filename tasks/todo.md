# Tasks: Content consolidation

Status: Phases 2–4, demo retirement, and signup compatibility correction are implemented locally. Current portal routes/profile/settings remain usable; the two portal edits are reverted. No retained environment was migrated/deployed. API-first rollout, deferred data cleanup, recovery review, and remaining content/history contraction are pending.

Source: [spec](../spec/SPEC-content-consolidation.md). Architecture/rollout: [plan](plan.md).

Paths below refer to the existing application/test project roots unless fully qualified. Names are proposals. Write failing behavior tests first. Split any task exceeding about five changed files before implementation; full mechanical deletions are the cleanup exception. Do not remove legacy controller/DTO/action contracts as part of storage cleanup.

## Verification commands

Run from the API repository root. Phase-2/3/4 verification uses these commands; execution results are recorded below.

- Restore/build: `make restore && make build`.
- Unit/repository/API suite: `make unittests`.
- Focused shared/new-API tests: `dotnet test src/SelfService.Tests/SelfService.Tests.csproj --filter 'FullyQualifiedName~Content&Category!=Integration'`.
- Focused legacy tests: `dotnet test src/SelfService.Tests/SelfService.Tests.csproj --filter '(FullyQualifiedName~News|FullyQualifiedName~Event|FullyQualifiedName~ReleaseNote|FullyQualifiedName~TestLegacyContent)&Category!=Integration'`.
- Real PostgreSQL/migration tests: `make integrationtests` (Docker; dedicated test volumes are disposable).
- Full suite: `make tests`.
- Format: `dotnet tool restore && dotnet csharpier --check .`.

Each source task also requires `make build`. Named suites below refer to the exact commands above. Verification must be executed and recorded, not assumed from inspecting a test.

## Phase-2 verification record

- `make tests`: 903 unit/repository/API tests and 19 real-PostgreSQL integration tests passed; no failures or skipped tests.
- 48 new tests cover the new model/API/authorization and PostgreSQL behavior.
- Build: zero warnings/errors. `dotnet csharpier --check .` and `git diff --check` passed.
- A deliberate inversion of the published-only highlight guard caused six domain tests to fail; the original condition was restored before final verification.
- Only additive new-table SQL was exercised in disposable test databases. No existing-data migration, legacy adaptation, deployment, or destructive cleanup was performed.

## Phase-3 verification record

- Six characterization cases passed on original implementations before switching storage; cross-API tests failed before each adapter and passed afterward.
- `make tests`: 930 unit/repository/API tests and 20 PostgreSQL tests passed, zero failures/skips and zero build warnings/errors. Phase 3 adds 27 non-integration cases and one PostgreSQL concurrency case.
- Wrong-type tests for News, Events, and Release Notes all failed with the mutation type guard temporarily removed, then passed after restoration.
- The two existing Release Note link-permission tests keep their assertions, with fixtures moved from the old repository stub to shared storage.
- No existing-data migration, demo/seed change, deployment, old-table deletion, or unrelated background-job modification was performed. Phase 4 is required before deployment.

## Phase-4 verification record

- `make tests`: 933 unit/repository/API tests and 32 PostgreSQL integration tests passed; 15 new phase-4 cases cover demo creation/rollback, populated backfill/conflicts/UTC/fallbacks, operational SQL, and fresh shared seeds.
- Seven migration cases failed before the backfill existed; seed cases failed before switching the CSV path; demo API cases failed before moving creation to shared content.
- Replacing explicit UTC conversion with a session-dependent cast caused both non-UTC timezone cases to fail; the explicit conversion was restored.
- An additional disposable Compose/pgup rehearsal copied populated legacy sources under Pacific/Auckland, retained old reads, and recorded once/skipped on retry. No retained environment or production backup/deployment was used.
- Old schemas/history and unrelated background-job changes remain untouched. Review [rollover notes](../docs/content-migration.md) and actual source UTC assumptions before phase 5.

## Contracts and foundations

- [x] **01 — Define and review the new content model and endpoints first.**
  - Acceptance: Focused [contract](../spec/content-api-contract.md) defines content/attachment fields, field ownership, enums/defaults, request/response shapes, new `/content` methods/routes, partial-update semantics, summary fallback, and authorization boundaries. Separate confirmed rules from technical proposals; do not couple this review to implementation of migration or legacy adapters.
  - Verify: User requested phase-2 execution against the drafted model/routes; implemented contract choices are recorded in the focused contract. Remaining legacy/data decisions are deferred to their later phases.
  - Dependencies: None.
  - Files: `spec/content-api-contract.md`, main spec, plan, task checklist (4). Phase-2 baseline is implemented and documented.

- [x] **02 — Characterize the unchanged frontend's API contract.**
  - Acceptance: Capture current create/read/update/delete requests, responses, envelopes, status codes, defaults, query behavior, resource links, highlight toggle, active toggle, category values, and attachment behavior. Resolve remaining compatibility/legacy draft-detail decisions before adapter work, without reopening confirmed defaults, Demo projection, full-body fallback, or guaranteed no-write rollover. Identify fixtures for actual frontend flows without modifying frontend code.
  - Verify: Focused legacy tests pass against the pre-change backend and detect intentional contract mutations. Record existing draft-detail behavior and agreed exceptions separately.
  - Dependencies: 01.
  - Files: News/Event/Release Note route tests plus shared API fixtures and contract notes (up to 5).

- [x] **03 — Implement the approved shared content model and invariants.**
  - Acceptance: Common typed ID, content discriminator, `Date`, status, summary/highlight rules, and audit metadata; no new-model active/category/version/history fields. Type immutability and default-Draft behavior are tested.
  - Verify: Focused shared tests; invalid final states fail before mutation.
  - Dependencies: 01 (new model/API baseline); legacy characterization is a phase-3 task.
  - Files: `ContentItem.cs` (including enums), `ContentItemId.cs`, domain tests (3).

- [x] **04 — Persist/query shared content with type-aware access.**
  - Acceptance: EF mapping/converter/repository support CRUD, mixed-type reads, fixed-type legacy queries, date boundaries, and stored-type lookup. No old route switches yet.
  - Verify: Shared repository tests and legacy characterization suite; PostgreSQL constraint proof follows in 06–07.
  - Dependencies: 03.
  - Files: context, ID converter, repository/interface, repository tests (5).

### Checkpoint — Contract and model

- [x] Contract baseline established; original successful legacy flows are executable characterization tests.
- [x] Domain/storage and legacy route tests pass with existing wire shapes/actions; draft privacy and approved category behavior are documented.

- [x] **05 — Add common attachment persistence/ownership.**
  - Acceptance: URL attachment links work for every content type with approved categories/metadata; queries and writes enforce parent ownership and preserve IDs. Shared deletion cascades links.
  - Verify: Focused shared tests; test foreign-parent IDs and omitted/empty collection behavior.
  - Dependencies: 04; Q4 resolved in 01.
  - Files: attachment model, repository/interface, context mapping, repository tests (5). Split extra ID/converter work if needed.

- [x] **06 — Add the new schema non-destructively.**
  - Acceptance: Forward SQL creates shared storage, agreed constraints/indexes, and attachment foreign keys without dropping legacy storage; confirmed Q6 optional-summary fallback and Q9 category-free storage are represented accurately; do not require highlighted items to have a stored summary.
  - Verify: PostgreSQL/migration suite on fresh schema; inspect real partial uniqueness/check/cascade behavior.
  - Dependencies: 05.
  - Files: additive migration and schema integration tests (2–3).

- [x] **07 — Rehearse backfill and preflight checks.**
  - Acceptance: Preserve current values/IDs/attachments; apply confirmed publication mapping and independent missing-modifier fallbacks. Detect collisions, timezone issues, missing summaries, and any unexpected legacy categories for review under the approved constant-`Demo` projection; preserve release-note seen-ID linkage.
  - Verify: PostgreSQL migration suite over populated legacy fixtures, both complete and missing metadata, expired News, past/future Events, and active/inactive Release Notes. Compare counts and actual field values/links; rehearse abort/retry.
  - Dependencies: 06 and the documented guaranteed no-write rollover/read-compatibility sequence, reviewed before migration work.
  - Files: backfill/preflight/verification SQL, fixture/tests, deployment notes (up to 5). Run live backfill within the user-guaranteed no-write interval; keep old reads valid until old pods retire. No writer-handoff implementation is needed.

### Checkpoint — Migration proof

- [x] Populated upgrade and fresh migration/seed paths work on disposable PostgreSQL.
- [x] Full-content fallback preserves summary-less highlights; legacy Demo projection/shared IDs and seeded reads work. Real source timezone/backup readiness remain phase-5 checks.

## New unified API

- [x] **08 — Read content through the new API.**
  - Acceptance: Proposed `GET /content` and `GET /content/{id}` return common DTOs and enforce reader/manager visibility against each actual type. Mixed-type filtering does not reveal unauthorized items; no `isActive` or category in new DTOs.
  - Verify: Focused shared/API tests for each type, mixed permissions, drafts, missing IDs, and new serialization.
  - Dependencies: 06 (additive schema); old-data backfill 07 is deferred to phase 4.
  - Files: new content controller/read resource, shared service, registration, API tests (5). Split service interface setup if needed.

- [x] **09 — Create all content types through /content.**
  - Acceptance: `POST /content` validates an explicit type and its permissions; defaults to Draft; supports explicit Published, summary, and attachment links. Actor/time metadata is server-owned; invalid types/statuses fail.
  - Verify: New-API create → read tests across all types, denied type permissions, and invalid input.
  - Dependencies: 08.
  - Files: controller/create request, shared service, create/service tests (up to 5).

- [x] **10 — Update publication, content, and attachments through /content.**
  - Acceptance: Approved update method supports common edits, `status`, and attachment reconciliation without changing type or creation metadata. Draft visibility and modifier attribution apply; unpublishing clears highlight atomically. Omission semantics follow the approved contract.
  - Verify: New-API update/ownership/authorization tests, publish/unpublish transitions, omitted versus explicit clearing, and metadata checks.
  - Dependencies: 09.
  - Files: controller/update request, shared service, update/attachment tests (up to 5).

- [x] **11 — Complete shared highlight and deletion paths.**
  - Acceptance: New create/update `isHighlighted` replaces the global selection atomically; false clears only the target. `GET /content/highlighted` returns any selected published type even after `Date` passes. Delete removes content/links. Use a non-whitespace summary when present, otherwise the entire current content, across every type; clearing a summary or editing fallback content must work without altering the optional stored summary. Enforce the agreed no-highlight response.
  - Verify: New-API tests plus PostgreSQL highlight concurrency/cascade tests; failed replacement preserves the previous highlight and unrelated data.
  - Dependencies: 10.
  - Files: shared service/repository, controller/resource projection, integration tests (up to 5); split delete and concurrency work if larger.

### Checkpoint — New API

- [x] End-to-end new-API paths work for all types, including defaults, mixed permissions, publication, attachments, and promotion.
- [x] Existing legacy route tests still pass; expanded frontend characterization and storage switching remain phase-3 work.

## Legacy compatibility adapters

- [x] **12 — Preserve News DTO/resource projections.**
  - Acceptance: Keep `body`, `dueDate`, summary/highlight/relevance fields, envelope, IDs, timestamps, and links exactly as required by old consumers; map values from shared content, not new-API DTOs.
  - Verify: News characterization/projection tests, including no accidental wire-field renaming.
  - Dependencies: 11.
  - Files: News resource(s), resource factory, projection tests (up to 4). Existing request DTOs remain unless an internal-only change is needed.

- [x] **13 — Adapt legacy News operations to shared management.**
  - Acceptance: Legacy News creates Published content; preserve existing update omission behavior; CRUD, relevance, and existing `POST /news/{id}/highlight` work with old shapes/codes/permissions. Old updates preserve new-only data; highlight permits missing summaries and uses the confirmed entire-body fallback, without generating/truncating text or changing the optional stored summary.
  - Verify: Legacy News flows and bidirectional new/legacy reads/updates; retain UTC-calendar relevance/order. Failed cross-type and unauthorized writes are covered.
  - Dependencies: 12.
  - Files: News controller, adapter/service mapping, registration, route/cross-API tests (up to 5).

### Checkpoint — News compatibility

- [x] Characterized News workflows remain usable against shared storage with the existing wire contract.
- [x] New API observes legacy writes and vice versa; no duplicate rows/business logic.

- [x] **14 — Preserve Event DTO/resource projections.**
  - Acceptance: Keep `description`, `eventDate`, `isUpcoming`, attachments, envelope, links, and the approved constant legacy category `Demo` using existing serialization. Accept but ignore submitted category values; no category persistence. Never substitute content discriminator for legacy category `type`.
  - Verify: Event characterization/projection tests; read migrated and new-API-created Events as `Demo`, then submit a different legacy category and verify the response remains `Demo` without new storage.
  - Dependencies: 11; apply confirmed Q9; coordinate resource-factory edits after 12.
  - Files: Event resource(s), resource factory, projection/compatibility tests (up to 5).

- [x] **15 — Adapt legacy Event operations to shared management.**
  - Acceptance: Legacy Events create Published content; preserve CRUD methods/codes, existing update behavior, and attachment reconciliation; upcoming returns five future Events plus latest held using exact-time boundaries. Existing old-client updates preserve new fields and approved category behavior.
  - Verify: Legacy Event flows and cross-API create/update/attachment tests, including Published legacy creation versus default-Draft `/content` creation, parent validation, and date boundaries.
  - Dependencies: 13, 14.
  - Files: Event controller, adapter/service mapping, registration, route/attachment tests (up to 5).

### Checkpoint — Event compatibility

- [x] Legacy Event category and attachment contracts work without new-API shape leakage.
- [x] News and new-API tests still pass.

- [x] **16 — Preserve Release Note DTO/resource projections.**
  - Acceptance: Keep `releaseDate`, `content`, `isActive`, audit fields, list envelope, and existing action links. `isActive` projects status; no duplicate stored flag or version/history requirement is introduced.
  - Verify: Release Note characterization/projection tests, including active/draft conversion and link allow values.
  - Dependencies: 11; coordinate factory edits after 14.
  - Files: release resources, resource factory, projection/contract tests (up to 5).

- [x] **17 — Adapt legacy Release Note operations and active toggle.**
  - Acceptance: Preserve supplied `isActive` and its existing omitted-field default on create, existing update field semantics, PUT/204 behavior, list ordering/`includeDrafts`, and `POST /{id}/toggle-active` plus links. Writes use shared state and no history/version logic; apply approved Q2 draft-detail policy explicitly.
  - Verify: Old frontend release create → edit → toggle → list/detail → delete flow; cross-API status visibility, new-only data preservation, permissions, and stable seen-note IDs.
  - Dependencies: 15, 16.
  - Files: release controller, adapter/service mapping, registration, release/cross-API tests (up to 5).

### Checkpoint — Both API surfaces

- [x] Characterized legacy contracts and cross-API visibility/consistency tests pass on shared storage.
- [x] PostgreSQL verifies simultaneous legacy-toggle and new-update highlighting; API tests verify publication toggles, clearing highlights, and independent permissions.

## Integration, rollout, and cleanup

- [x] **18 — Move the legacy demo writer (superseded by Task 24 retirement).**
  - Historical phase-4 acceptance: demo creation mirrored into shared Event content. The user subsequently approved removing DemoRecording and its CRUD entirely; Task 24 removes this bridge while keeping canonical Event IDs/links.
  - Verify: Demo creation API/service tests and both Event API representations.
  - Dependencies: 17.
  - Files: demo service, registration if needed, demo integration tests (up to 3).

- [x] **19 — Update the fresh seed path.**
  - Acceptance: Common content/attachment seeds and order work after full migration history, without duplicate demo content or references to dropped tables. Cover all three content types and approved compatibility metadata if any.
  - Verify: PostgreSQL/migration suite from an empty disposable database; inspect state, dates, attachments, category compatibility, and highlight uniqueness.
  - Dependencies: 18.
  - Files: new seed CSVs/order/test plus mechanical old seed deletions; split beyond five non-deletion files.

- [ ] **20 — Prove backend-only release and recovery.**
  - Acceptance: Preserved News/Event/Release Note content flows pass against the consolidated backend, including edits of new-API-created content representable by old UI. Legacy signup/profile/write contracts remain alongside canonical APIs, with no portal deployment required. Verify quiet settings writes during mixed-binary rollover and run deferred old-key cleanup only after old instances retire. Rehearse the live/no-maintenance rollout under the user-guaranteed absence of content writes during rollover: transactional backfill, old/new read continuity, migration-init serialization/retry, bounded locking, ready serving pods, and recovery on populated/fresh databases. Verify normal writes after cutover; no dual-write or writer-handoff feature is required. Record any new feature not representable in old UI without requiring UI changes.
  - Verify: Full suite, cross-API/PostgreSQL concurrency tests, unchanged-frontend contract/flow suite, and documented deployment/recovery rehearsal. No live deploy implied.
  - Dependencies: 19 and the documented guaranteed no-write rollover sequence, including verified per-pod migration serialization and old-reader retirement.
  - Files: integration fixtures/tests and release/recovery notes (up to 5).

### Checkpoint — Retirement readiness

- [ ] All writers, including old HTTP adapters, use shared storage; old binaries/readers are retired under Q8.
- [ ] Backend-only frontend compatibility and recovery evidence reviewed before destructive schema work.

- [ ] **21 — Retire obsolete storage/domain implementations, not legacy APIs.**
  - Acceptance: Remove old persisted entities, repositories/services, history/version logic, and obsolete mappings only after callers/tests are ported. Keep required legacy DTO/enums/controllers/action links/adapters and their behavioral tests. Preserve CRUD/date/permission coverage.
  - Verify: Unit suite/build after each compiler-guided removal batch; reference search distinguishes old persistence from intentionally retained compatibility types and historical SQL.
  - Dependencies: 20.
  - Files: domain/services/persistence mappings and test builders/stubs; expand into compile-safe batches of about five files before coding. Mechanical deletions may exceed that limit.

- [ ] **22 — Contract obsolete database storage.**
  - Acceptance: Separate forward migration drops old content/attachment/history tables only after writer retirement and verified backfill. Preserve all consolidated current content and any explicitly approved compatibility data; history deletion remains the approved destructive exception.
  - Verify: PostgreSQL upgrade/schema-contract tests, before/after counts/values/relationships, and reviewed backup/recovery limits.
  - Dependencies: 21 plus operational retirement approval.
  - Files: destructive migration, schema tests, recovery notes (3). Do not execute against real environments during agent planning/tests.

- [ ] **23 — Final contract and acceptance review.**
  - Acceptance: AC1–AC10 have evidence. Document new `/content`, canonical settings reads, retained legacy content/signup/profile/write contracts, and post-rollout key cleanup. No frontend/client regeneration or campaign change is required. No skipped tests, new suppressions, or weakened checks.
  - Verify: Restore/build, full suite, formatting, final diff/reference review, populated-upgrade/fresh-seed results, and frontend compatibility flow evidence. Report unrun commands/environment blockers honestly.
  - Dependencies: 22.
  - Files: spec, task status, API/release notes, focused missing test cases (split any behavior fix into a separate task).

## User-approved follow-up

- [x] **24 — Retire DemoRecording and use canonical event naming (HTTP break superseded by Task 25).**
  - Acceptance: Remove runtime DemoRecording/CRUD/obsolete permissions and seed; keep canonical shared Event IDs/attachments. Guarded forward migration drops the table only when every demo is represented as shared Event. Use canonical signup logic/storage while Task 25 preserves old HTTP contracts. Old-key cleanup is deferred; the two portal edits are reverted.
  - Verify: `make tests` passed 931 unit/API/repository and 38 PostgreSQL tests, zero failures/skips and zero build warnings/errors. Full CSharpier, targeted portal Prettier, and portal production build passed (bundle-size warning). Eleven new cases replace seven obsolete recording/bridge cases; canonical-key precedence mutation was caught and restored. No browser test or live deployment was performed.
  - Dependencies: content backfill preparation and the explicit user approval to remove DemoRecording; production rollout/recovery remains Task 20.
  - Files: see [implemented delta](../spec/SPEC-retire-demo-recordings.md), which records the mechanical deletions, migration guards, frontend boundary, and test evidence.

- [x] **25 — Restore API-first event-signup compatibility.**
  - Acceptance: Keep `/demos/signups` and `/events/signups` over one service/policy, each with its own self link. `/me` keeps only its old preference name; new `GET /me/settings` exposes the canonical shape. POST accepts either alias and rejects ambiguity/invalid booleans. Reads handle old/new storage, writes store one canonical value, and bulk key cleanup is outside startup until old instances retire. Revert only prior portal edits; no frontend release required.
  - Verify: `make tests` passed 947 unit/API/repository and 39 PostgreSQL tests, zero failures/skips and zero warnings/errors. Includes unchanged-frontend opt-out round trips, raw single-key storage, both self links/privacy policies, first-write persistence, converter precedence, and startup-ledger/deferred cleanup. Four tests caught an alias-validation mutation, restored before final verification. Portal tracked diff is empty; unchanged build passed (bundle-size warning). See [implemented delta](../spec/SPEC-event-signup-compatibility.md).
  - Dependencies: Task 24; actual rollover/cleanup is still Task 20, not an action performed here.

### Checkpoint — Final review

- [ ] One persisted content model/common service, a new unified API, and compatible legacy APIs are verified.
- [ ] No runtime revision-history/version concept or event-category storage; legacy category `Demo` is a compatibility projection only.
- [ ] Current content/attachments/seen IDs are preserved and unchanged frontend workflows work.
- [ ] Human approves release evidence; production deployment is a separate action.
