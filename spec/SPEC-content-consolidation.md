# Spec: Content consolidation — V1

Status: Phases 2–4, demo retirement, and signup compatibility correction are implemented locally. Frontend-used routes/profile/settings remain stable alongside canonical APIs; portal changes are deferred. No retained database was migrated/deployed; rollover/recovery and remaining content cleanup are pending.

Source: [Confirmed intent](../docs/intent/content-consolidation.md).

**Contract:** [New content model and endpoint contract](content-api-contract.md). It records implemented new-API DTO/HTTP choices and phase-3 legacy compatibility behavior. Both HTTP surfaces now use shared content rows/service and global highlighting, without changing valid legacy payloads/actions/links. Demo creation and seeds now use shared content. Backfill is prepared/rehearsed, but has not run on a retained environment. Review the [rollover notes](../docs/content-migration.md) before phase-5 deployment.

## Objective

Replace three persisted content models and duplicated management implementations with one model for News, Events, and Release Notes. Expose the consolidated model and shared management through a new `/content` API. Update the existing endpoint families to use shared storage without changing their contract with the current frontend, so the backend can be released independently. This supersedes the earlier decision permitting breaking changes on the existing routes.

This is one consolidation capability, not separate independently shipped products. Implementation slices and deployment stages are described in the [provisional plan](../tasks/plan.md).

## Confirmed requirements

| ID | Requirement |
| --- | --- |
| R1 | One content database model, distinguished by a new content-type column. No event-category field in the new model/API. Legacy Event category always projects `Demo` in the existing wire format; incoming category values are accepted but ignored, with no category persistence. |
| R2 | All types support title, content, attachments, and an optional frontpage summary. |
| R3 | `Date` replaces `DueDate`, `EventDate`, and `ReleaseDate` in persistence; interpretation depends on content type. |
| R4 | All types have Draft/Published state. New `/content` creation defaults to Draft; authorized managers may explicitly choose Published on creation or change status through normal updates. The new API needs no dedicated publication routes. No stored `IsActive` or new-API `isActive` field; retain legacy `isActive` as a state projection. Legacy News/Event creation remains Published; legacy Release Note creation maps its existing `isActive` input and omission behavior to shared state. |
| R5 | All types track `CreatedBy`, `CreatedAt`, `ModifiedBy`, and `ModifiedAt`. |
| R6 | At most one item is highlighted across all types. Authorized managers set `isHighlighted` through normal create/update requests: `true` atomically replaces the previous highlight; `false` clears this item's highlight. A highlighted item must be published; if its summary is missing/empty/whitespace, use its entire body/content as the display fallback, without truncation or generated text. Returning it to draft clears highlighting. Passing `Date` does not clear or hide a highlight; date filtering applies to type-specific lists, not highlight selection. No dedicated highlight actions in the new `/content` API; preserve the legacy News highlight action as an adapter. |
| R7 | Remove revision-history code, version counters, and the existing history table and its data. |
| R8 | Preserve existing News, Events, and Release Notes routes and frontend contracts, including payloads, actions, links, response codes, date filtering/ordering, and update semantics, while replacing their underlying storage. Resolve conflicts with new invariants explicitly before implementation. |
| R9 | Frontend changes and email-campaign consolidation are excluded. Earlier portal signup edits are reverted; frontend migration to canonical contracts is later work. |
| R10 | New APIs coexist with legacy frontend contracts: content routes, `/demos/signups`, legacy `/me` JSON, and old settings writes remain usable over canonical logic. No frontend deployment is required. |
| R11 | Users authorized to manage a content type may view its drafts in lists and by ID. Ordinary readers may view only published items. |
| R12 | A new `/content` route family provides consolidated content management and reads, including `GET /content/highlighted`. Legacy content CRUD remains available through compatible adapters to the same management service. |
| R13 | Migrate existing News and Events as Published; map Release Note `IsActive = true` to Published and false to Draft. The new Draft default does not retroactively unpublish existing content. |
| R14 | Preserve recorded modifier metadata; fill only missing `ModifiedAt` from `CreatedAt` and missing `ModifiedBy` from `CreatedBy`. Document these as migration fallbacks, not proven historical attribution. |
| R15 | Roll out live without a planned maintenance window or material interruption. The user guarantees no affected-content writes during rollover; rely on this explicit operational precondition and use a simple transactional backfill, without dual writes/write synchronization. Preserve old-reader schema compatibility until old pods retire. |

### User-approved follow-up: retire DemoRecording

See [demo retirement](SPEC-retire-demo-recordings.md) and its later [compatibility correction](SPEC-event-signup-compatibility.md). Unused recording CRUD/storage are retired, but `/demos/signups` remains over the canonical signup service. `/me` keeps its old JSON preference; new `/me/settings` reads expose the canonical shape and writes accept either valid alias. Bulk old-key cleanup is deferred until old instances retire. The portal remains unchanged. Only the guarded DemoRecording drop is an early destructive exception; other content/history tables remain until phase 6.

## Current implementation and type-specific retrieval semantics

| Endpoint family | Persistence | Content/date fields | Specialized retrieval |
| --- | --- | --- | --- |
| `/news` | `NewsItem` | `Body`, `DueDate` | `/relevant`: expiry >= current UTC date, ordered by expiry ascending. Expired items remain accessible elsewhere. |
| `/events` | `Event`, `EventAttachment` | `Description`, `EventDate` | `/upcoming`: up to five future items ordered ascending, plus the latest held item. Future uses exact UTC now; held includes equality. |
| `/release-notes` | `ReleaseNote`, `ReleaseNoteHistory` | `Content`, `ReleaseDate` | List active notes ordered by release date descending; authorized `includeDrafts` includes drafts. A future release date does not delay publication. |

Current mutations: News and Events update with `POST /{id}` and return the resource; Release Notes update with `PUT /{id}` and return 204. News has `/highlight`; Release Notes has `/toggle-active`. All three have create, list, detail, and delete operations. These legacy payloads, methods, envelopes, links, response codes, and action routes must remain compatible with the current frontend. Capture them in characterization tests before changing adapters; improvements to the new API are not permission to redesign the old one. Default all-News/all-Events ordering is not explicitly defined; do not invent a guaranteed order as part of this refactor.

Management uses named global `SystemAdmin` RBAC permissions per type/action. Authentication applies to controller routes. Draft-listing permission currently exists only for Release Notes. Release-note detail currently does not enforce draft visibility. Phase 3 applies R11's agreed draft policy to legacy detail as well: ordinary readers receive 404 for drafts. This is a documented security correction to the old draft-detail exposure, not a byte-for-byte preservation of that leak.

Other dependencies:

- `SeenReleaseNoteIds` stores release-note IDs inside member settings; preserve IDs and its existing frontend-owned behavior.
- DemoRecording CRUD/storage and the phase-4 bridge are retired; current Event IDs/links remain canonical. Both signup URLs share the member-preference service independently of the removed table. EF reads either stored key, writes one canonical preference, and preserves legacy HTTP profile/write contracts.
- Attachment records are URL links with a type, optional description, and creation timestamp, not uploaded binary files.
- News highlighting already has a database partial unique index. A consolidated implementation must preserve cross-request safety, not just check uniqueness in application code.

## Shared model — phase-2 baseline

The shared model is implemented using these names and rules. Legacy-data conversion is still a later phase.

| Field | Proposed meaning |
| --- | --- |
| `Id` | Shared content identifier, preserving existing UUIDs where collision checks permit. |
| `Type` | `News`, `Event`, or `ReleaseNote`; selected and validated on new `/content` creation, with per-type authorization. Legacy adapters derive it from their route. Immutable after creation. |
| `Title`, `Content` | Common strings; preserve existing rich-content strings without transformation. |
| `Date` | Type-specific date described by R3. |
| `Status` | `Draft` or `Published`, the only stored publication state. New `/content` creation defaults to Draft; managers select status on its normal create/update requests. Legacy defaults and `/toggle-active` map to this state without a second stored flag. |
| `FrontpageSummary` | Optional string, also optional while highlighted. Use a non-whitespace summary when present; otherwise highlighted display uses the entire current `Content`. Preserve the optional stored value rather than copying content into it. |
| `IsHighlighted` | Shared flag managed through `isHighlighted` on normal create/update requests. `true` atomically replaces the global highlight; `false` clears this item's highlight. |
| `CreatedBy`, `CreatedAt` | Immutable creation attribution. |
| `ModifiedBy`, `ModifiedAt` | Last mutation attribution, initialized from creator/time on creation. |

Use a `ContentItem` table/entity and a related `ContentAttachment` table/entity. Attachments have an ID, parent content ID, URL, attachment type, optional description, and creation timestamp. Retain attachment categories; removing event categories does not mean removing attachment categories.

Use one shared service/repository for common operations, a new `/content` controller/DTO layer, and legacy adapters for existing contracts, queries, and permissions. New shared DTOs must not replace legacy wire DTOs. Do not retain three independent persisted entities or introduce subtype-specific storage. Child attachments do not constitute a separate content subtype model.

Shared rules and implemented phase-2 choices:

- Type immutability: new `/content` creation accepts a valid discriminator; updates cannot change it. Authorize reads/mutations against the actual stored type, including mixed-type lists and direct ID access. Legacy routes additionally scope identifiers to their fixed type; a News route cannot edit an Event with a known ID.
- A single database-enforced highlight slot spans all content types. Replacing the highlight is atomic and leaves at most one winner under concurrent requests. Validate the complete requested state (publication and highlight) before changing any item, including the previous highlight.
- Highlighting is editorially controlled: passing `Date` never clears the flag or excludes the item from `GET /content/highlighted`. Expired News and past Events remain eligible while published, with full-content fallback if no summary is present. No expiry-driven background mutation is required; deletion naturally removes the selected item.
- Omission semantics: creation without `isHighlighted` defaults to false; partial updates without it preserve the existing flag, except that returning an item to Draft always clears highlighting.
- Reject highlighting drafts. Missing/empty/whitespace summaries do not block highlighting; clearing a summary while highlighted switches display to the full current content. Apply this across types, existing migrated data, and both API surfaces. Unpublishing still clears highlighting in the same transaction.
- Effective highlighted summary is the stored non-whitespace `FrontpageSummary`, otherwise the complete current `Content`. Do not truncate, generate text, strip content, or populate the stored summary as a side effect of reading/highlighting. Content edits are reflected immediately when fallback is in use. Preserve legacy DTO shapes and body/summary semantics while supplying the same effective display behavior.
- Partial-update behavior: omitting `status` preserves the existing state; the Draft default applies only to creation. Reject unsupported status values rather than silently defaulting them.
- Content edits, attachment changes, status changes, and highlight changes update modifier metadata. Replacing a highlight also updates the former highlighted item's modifier metadata.
- Metadata comes from the authenticated actor and server clock, not the request body. Use the existing injectable clock consistently.
- New attachment update semantics match Events: omitted collection leaves it unchanged; supplied collection reconciles it; empty collection deletes all. Validate every referenced attachment belongs to the target item before changing anything. Delete content and its attachments atomically.

The Draft default, manager-only draft visibility, and explicit `status`/`isHighlighted` create/update controls apply to the new `/content` API for all types. Legacy creation mapping is confirmed: News/Events create Published content; Release Notes honor existing `isActive` input/omission behavior. Do not apply the new Draft creation default or new required fields to old clients. New-API permission mapping, UTC storage, and attachment contract details are recorded in the implemented focused contract. Legacy compatibility/data-conversion questions remain below for later phases.

## API contract direction

### New `/content` API

**Implemented in phase 2:** Unified routes for the consolidated model, using the focused contract's DTOs and responses:

| Method/path | Purpose |
| --- | --- |
| `GET /content` | List accessible content, with an optional type/status filter. Filter each result by its stored type and the caller's permissions. |
| `POST /content` | Create content with an explicit validated `type`; defaults to Draft. |
| `GET /content/{id}` | Read an item, subject to publication/type-specific permissions. |
| `PATCH /content/{id}` | Partial update, including `status`, `isHighlighted`, summary, and attachments. Type remains immutable. |
| `DELETE /content/{id}` | Delete content and its attachment links. |
| `GET /content/highlighted` | Read the published global highlight across all types. |

Use a new shared item shape: `id`, `type`, `title`, `content`, `date`, `status`, `frontpageSummary`, `isHighlighted`, `attachments`, and audit metadata. No `isActive`, version, or event-category field. Enums use string names; the list envelope is `items`, with all readable content by default and creation-date descending order. Routes use Guid ID constraints; the focused contract records PATCH/201/204 behavior and summary projection. Legacy resource links remain unchanged in this phase.

Authorized managers set publication and highlighting through normal new-API create/update requests, not dedicated actions. They may explicitly create Published content; otherwise creation defaults to Draft. `isHighlighted: true` atomically replaces the previous selection; false clears only the target. Published state is required; a summary is optional, with entire-content fallback when absent. Passing `Date` never clears or hides the highlight. No-highlight response remains Q3.

Managers may see drafts of types they manage in lists and by ID; ordinary readers see only published content. Never trust a request's type to authorize an existing item. Mixed-type list authorization must be applied before pagination, if pagination is introduced, and must not expose unauthorized counts or items. No new permission namespace is assumed; map existing permissions explicitly.

### Legacy APIs: preserve the frontend contract

**Confirmed:** `/news`, `/events`, and `/release-notes` remain available with their current request/response fields, envelopes, routes, methods, links, success codes, query behavior, and update semantics. The unchanged frontend continues using them after the backend release. They adapt to shared management/storage; do not keep three persisted content models or duplicate business rules.

| Legacy field/action | Compatibility responsibility |
| --- | --- |
| News `body`, `dueDate` | Map to/from shared `Content`, `Date`; retain existing field names on these routes. |
| Event `description`, `eventDate` | Map to/from shared `Content`, `Date`; retain existing attachment shape/reconciliation. |
| Release Note `content`, `releaseDate`, `isActive` | Preserve fields; derive/map `isActive` from/to Draft/Published without another stored flag. |
| `POST /release-notes/{id}/toggle-active` | Keep action and resource link; translate to shared publication transition. |
| `POST /news/{id}/highlight` | Keep toggle behavior; translate to shared global highlight management. |
| Event category `type` | Always return legacy `Demo` using its existing serialization. Accept but ignore incoming category values; no category persistence. The user confirms only demos were used. Never substitute the new content discriminator for this legacy field. |

Confirmed legacy creation mapping: `/news` and `/events` create Published content; `/release-notes` maps `isActive: true` to Published and false to Draft, retaining existing omitted-field behavior. Legacy update semantics remain unchanged: omitted fields do not acquire new meanings and Release Note updates do not newly apply `isActive` if they did not before. Old update requests must not erase new-only fields/attachments merely because they cannot send them.

Phase 3 reconciles legacy draft/highlight behavior with shared rules: legacy draft detail is manager-only, and active-toggle calls returning highlighted content to Draft clear its highlight atomically. Missing-summary behavior is resolved for all types/APIs: use the entire current content, without rejecting the highlight or requiring legacy clients to supply a new field. Do not silently weaken invariants, invent summaries, or change legacy defaults. The constant legacy `Demo` category is explicitly approved based on actual usage; other submitted categories no longer round-trip and are intentionally ignored. The pre-change characterization and post-adaptation cross-API tests document these behaviors.

The current News-only relevance feed cannot expose highlighted Events/Release Notes. Legacy readers continue receiving type-specific representations; consuming new cross-type frontpage behavior requires a future frontend change, not this backend release. The new highlight read never leaks drafts. Existing specialized feeds retain their date filtering and exclude new drafts as agreed.

### Release independence

Run contract/flow tests for the unchanged frontend's API calls against the new backend. New `/content` consumers and legacy consumers must read/write the same item IDs and state. No frontend code changes, API-client regeneration, removal of old action routes, or frontend deployment may be required for this release. Future legacy deprecation is separate work with its own migration plan.

## Migration and deployment requirements

- Add forward SQL migrations; do not rewrite previously applied migration files.
- Preserve current titles, rich-content strings, dates, creation metadata, attachments, and highlight selection. Preserve existing modification metadata where available.
- Confirmed state backfill: existing News/Events become Published; Release Note `IsActive = true` becomes Published and false becomes Draft. The Draft creation default is not applied retroactively. Preserve existing type-specific date filtering; this mapping does not make expired News relevant or past Events upcoming. Approval of operational migration execution remains separate.
- Confirmed missing-metadata fallback: `ModifiedAt = CreatedAt` only if absent; `ModifiedBy = CreatedBy` only if absent. Preserve existing values independently: for example, retain a News item's recorded modification timestamp even when its modifier identity needs a fallback. Document fallback provenance in the migration notes; it is not evidence that the creator performed an unrecorded edit.
- Check cross-table UUID collisions before choosing a single UUID primary key. Abort with a report rather than silently overwrite or regenerate linked release-note IDs. Preserve attachment IDs and parents.
- Preserve existing summary-less highlights. All types use the approved full-content fallback at display/projection time; no migration-time summary generation, content copy, highlight clearing, or database constraint requiring a summary when highlighted. The highlight-must-be-Published invariant and global uniqueness still apply.
- Existing SQL columns are `timestamp` without timezone. The backfill uses explicit `AT TIME ZONE 'UTC'`, based on legacy EF writes normalizing values with `ToUniversalTime`. Tests prove independence from session timezone. Production data/manual-import timezone history has not been inspected: verify representative authored dates as a phase-5 precondition (Q7), rather than treating tests as proof about unseen data.
- Compare counts and representative field values per type, attachment ownership, highlight state, and seen-ID linkage before cutting over.
- Confirmed rollout plan (Q8): live migration with no planned maintenance window/material interruption. The user explicitly guarantees no writes to the affected content during rollover. Treat that as the operational precondition for a small transactional backfill and staged expand/cutover/contract; do not add dual writes, temporary write synchronization, request blocking, or a writer-handoff subsystem. Verify completion before writes resume against shared storage.
- Repository deployment evidence: `chart/templates/deployment.yaml` runs migrations in each new pod's init container and does not specify a Deployment strategy; `chart/values.yaml` defaults to one replica. Old pods may keep serving reads while the new pod migrates. Keep old read schemas intact during that overlap, verify migration-runner serialization/retry behavior, and drop old tables only after old-reader retirement. No concurrent content-write mechanism is needed under the user's guarantee.
- Rehearse backfill, old/new reads across rollout, migration serialization/retry, and normal writes after cutover. Bound transaction/lock duration to avoid materially interrupting reads and postpone destructive drops to a later verified stage. Record when the guaranteed no-write period starts and ends in release notes/runbook; this is operational coordination, not a new enforcement feature.
- Remove old persisted models/repositories and history/version logic after routes and the demo writer use shared storage. Preserve legacy wire DTOs, action routes, resource links, and necessary adapter types. Drop obsolete tables only after old binaries/readers are retired, the confirmed Q6 full-content fallback and Q9 `Demo` projection are verified, and migration verification passes.
- History data deletion is explicitly approved. It remains irreversible without a backup: rehearse restore procedures and document the point beyond which reverting application binaries is insufficient. Do not claim a down migration recreates deleted history.
- Update seed data and its order, including the legacy demo seed/migration path, so fresh databases and upgraded databases both work.

## Success criteria and verification cases

| ID | Testable result |
| --- | --- |
| AC1 | New `/content` CRUD and all three legacy families use one stored model/service. New-API operations authorize the actual type; legacy routes reject cross-type IDs. Writes through either API are observable through the other without duplicate content rows. |
| AC2 | Each type accepts URL attachments and summaries, preserves omitted attachments on update, and prevents cross-item attachment mutation. |
| AC3 | New `/content` items of every type default to Draft when no status is supplied; authorized managers can explicitly create Published items and publish/unpublish via normal updates. Publication is never inferred from `Date`. Managers can retrieve their type's drafts through lists and detail, while ordinary readers cannot; public-facing feeds never return drafts. Legacy News/Event creation remains Published; legacy Release Note creation honors existing `isActive` input/defaults. Preserve `/toggle-active` and its action link as an adapter. |
| AC4 | Normal create/update requests with `isHighlighted: true` select a published item with an optional summary and atomically replace any previous selection across types; `false` clears only that item's highlight. No new-API dedicated highlight action is needed; the legacy News highlight action remains a compatible adapter. Concurrent requests across both APIs cannot leave two highlights. `GET /content/highlighted` returns the selected item of any type, including expired News or past Events, and never returns drafts. Passing `Date` does not clear or hide the selection. Draft-highlight attempts fail without partial changes; missing/whitespace summaries instead use full content. Tests cover each type, explicit summary precedence, clearing summaries, content edits while using fallback, and unchanged optional stored summaries. |
| AC5 | Unpublishing clears highlighting; edits, attachment/status/highlight changes update modifier identity/time without altering creation metadata. |
| AC6 | News midnight/date-boundary tests, exact Event now-boundary tests, and Release Note descending/future-date tests preserve the documented date semantics. |
| AC7 | Migration preserves current content, IDs, attachment links, and dates; existing News/Events become Published, active Release Notes become Published, and inactive Release Notes become Draft. Recorded modifier fields remain unchanged; missing timestamps/identities independently use creation fields as documented fallbacks. Migration detects collisions and invalid highlights and works for seeded and upgraded databases. A live-rollout rehearsal uses the guaranteed no-write period, keeps old/new reads working, and verifies normal writes after cutover without a planned outage; destructive cleanup occurs only after old-reader retirement. |
| AC8 | No runtime revision-history writes, model, or version counter remains; obsolete history data/table is removed in the approved contract phase. Old migration files remain as historical schema steps. |
| AC9 | DemoRecording CRUD/table retire only after shared Event representation is verified. Legacy signup/profile/settings contracts remain compatible; canonical settings have a separate read shape, and old/new payloads map to one preference without opt-out loss. Deferred cleanup preserves other JSON/seen IDs; no portal change is required. |
| AC10 | Characterization tests preserve legacy fields (`isActive` and category `type` included), envelopes, actions, links, status codes, defaults, and update/query semantics, with the approved exception that legacy Event categories always return `Demo` and incoming category values are ignored. New `/content` tests cover the new DTOs without `isActive`/category. Unchanged frontend API flows pass on the new backend; no frontend or campaign changes/deployment are required. |

## Tech stack and project structure

Existing stack: C#/.NET 8, ASP.NET Core, EF Core/Npgsql 9.0.4, PostgreSQL, xUnit 2.4.2, Moq 4.18.4, SQLite-backed repository tests, and Docker-backed PostgreSQL integration tests. No new dependency is proposed.

- `src/SelfService/Domain/Models/`: entities, IDs, repository interfaces.
- `src/SelfService/Domain/Services/`: management services and authorization.
- `src/SelfService/Infrastructure/Api/Content/`: proposed new unified controller, requests, and resources.
- `src/SelfService/Infrastructure/Api/{News,Events,ReleaseNotes}/`: preserved legacy contracts and compatibility adapters.
- `src/SelfService/Infrastructure/Api/ApiResourceFactory.cs`: resource/link projections.
- `src/SelfService/Infrastructure/Persistence/`: mappings, repositories, converters.
- `src/SelfService/Configuration/Domain.cs`: dependency registration.
- `src/SelfService.Tests/`: unit, route, repository, and integration tests.
- `db/migrations/`, `db/seed/`: forward SQL migrations and seed CSVs.
- `docs/intent/`, `spec/`, `tasks/`: intent, requirements, provisional planning artifacts.

## Commands

Run from the API repository root. These commands are grounded in the Makefile/tool manifest; they have not been executed for this documentation-only change.

```bash
# Restore and build.
make restore
make build

# Non-integration tests (includes local repository tests).
make unittests

# Focused existing characterization tests.
dotnet test src/SelfService.Tests/SelfService.Tests.csproj --filter 'FullyQualifiedName~TestEvent|FullyQualifiedName~TestNewsItemService|FullyQualifiedName~TestReleaseNoteRoutes|FullyQualifiedName~TestReleaseNoteRepository'

# PostgreSQL/Docker migration and integration tests, then the full suite.
# integrationtests starts/stops the dedicated itst Compose project and deletes its volumes.
make integrationtests
make tests

# Formatting check matching CI.
dotnet tool restore
dotnet csharpier --check .

# Local API (requires configured dependencies/environment).
make dev
```

The development Compose `pgup` service sets `LOCAL_DEVELOPMENT=1` and recreates its database. Never use it against a database whose contents must be retained for migration verification.

## Code style

Follow nullable reference types, typed IDs, PascalCase members, existing asynchronous naming conventions, and CSharpier formatting. Do not introduce new warning suppressions. Both application and test projects treat warnings as errors.

Existing style example from `NewsItemService` (a style reference, not a proposed dependency on its legacy model):

```csharp
[TransactionalBoundary]
public async Task<NewsItem> CreateNewsItem(NewsItem newsItem)
{
    await _newsItemRepository.Add(newsItem);
    return newsItem;
}
```

New shared domain/service contracts should not depend on route-specific request DTOs. Keep controller adapters thin and business rules shared.

## Testing strategy

Write failing tests before each behavior change. Use xUnit/Moq for domain/service rules, existing API test builders for authorization and response contracts, and repository tests for mappings and filters. Use real PostgreSQL integration tests for SQL backfill, partial indexes, foreign-key cascading, UTC/date conversion, and concurrent highlighting; SQLite alone cannot prove these guarantees.

Preserve existing behavior coverage while porting tests away from removed models. Delete history-specific assertions only as part of the explicitly approved history removal, not as a way to make other failures pass. Existing commands collect coverage; no numeric coverage threshold has been agreed. Do not invent a threshold or weaken existing checks.

## Boundaries

- **Always:** Preserve non-history content and IDs; scope all operations by type and permissions; validate untrusted input; test migrations in disposable databases; keep each implementation slice buildable and verified.
- **Ask first:** Resolve remaining portions of Q2–Q4 and Q7, document the guaranteed no-write rollover and old-reader retirement under Q8, and review exact new DTOs before affected tasks; approve deployment/restore procedures before destructive migrations, new dependencies, permission changes, or exceptions to legacy compatibility. Permission to break existing payloads has been superseded.
- **Never:** Require frontend/email-campaign changes for this compatibility rollout, add revision tracking, invent historical attribution, silently regenerate IDs, edit vendor files, rewrite old migrations, or run destructive migrations against a real environment during planning.

## Out of scope (deferred)

- Frontend redesign and API-client migration: separate work. Existing signup URL/profile/settings contracts remain available; prior portal edits are reverted.
- Email campaigns: intentionally outside this content consolidation.
- Event categories in the new model/API: excluded. Legacy category compatibility is implemented as an approved constant `Demo` projection, with no category storage.
- Scheduled publication, revision history/restore, content conversion, and binary-upload infrastructure: not requested.
- Frontend migration to `/content` and legacy API removal/deprecation: later work. Compatibility adapters are required in V1, not deferred.
- General API redesign, pagination changes, and unrelated legacy demo synchronization fixes: avoid expanding this consolidation.

## Open questions / approval gates

1. **Q1 — Resolved: revised API architecture:** New `/content` provides the consolidated contract and management API. Existing endpoint contracts are preserved through adapters so this ships without the frontend. This supersedes breaking-legacy-payload permission and prior plans to retire old actions. Review exact new DTOs and proposed CRUD methods.
2. **Q2 — Implemented through phase 3:** New `/content` defaults to Draft, accepts explicit Published creation and status updates, and permits type managers to read drafts. Keep legacy `isActive` and `/toggle-active`. Legacy creation mapping is confirmed: News/Events create Published content and Release Notes preserve existing `isActive` input/defaults. Phase 2 maps new-API create/update/delete to existing per-type permissions; any management permission permits draft reads, including the legacy Release Note toggle and draft-listing permissions for read access only. New list default is all readable items, unauthorized Draft filters yield empty lists, inaccessible details return 404, and enums use string names. Phase 3 retains old mutation permissions and 401 responses, honors dedicated draft-list/active-toggle grants, and closes legacy draft-detail exposure with the agreed manager/reader policy (ordinary readers get 404). Old successful payloads and action links remain intact.
3. **Q3 — Implemented through phase 3:** New `/content` writes use `isHighlighted`; `GET /content/highlighted` returns the cross-type selection. Preserve the old News highlight action as an adapter. Passing `Date` never clears/hides the highlight. Phase 2 returns 204 for no highlight; omitted PATCH fields are preserved, creation defaults are Draft/not highlighted, and explicit null clears only optional summary. Highlighted reads project the effective summary without updating stored summary. The legacy News highlight action now uses the same transaction/lock/global slot, and Release Note unpublishing clears the shared highlight. PostgreSQL concurrency and API tests cover both surfaces. Q6 confirms full-content fallback when no summary is present, for all types and both APIs.
4. **Q4 — Phase-2 baseline implemented:** Retain URL/type/optional description/creation time and IDs. New API collection updates reconcile existing owned IDs, add new entries without IDs, preserve omission, and delete all for an empty array. Require absolute HTTP(S) links. Parent and creation metadata are server-owned. No additional attachment modifier history/metadata or upload infrastructure is added.
5. **Q5 — Resolved: audit backfill:** Preserve existing `ModifiedAt`/`ModifiedBy`; fill only missing values from `CreatedAt`/`CreatedBy`, respectively. The user approved these documented migration fallbacks, not a claim about who made an unrecorded edit. Initialization of new items' modifier metadata from creation metadata is implemented in phase 2, distinct from the pending legacy backfill.
6. **Q6 — Resolved: full-content highlight fallback:** For any highlighted item without a non-whitespace summary, use its entire current body/content. This supersedes the earlier required-summary rule. Apply across all types, existing data, and both APIs; do not reject/clear the highlight, truncate/generate text, or overwrite the optional summary. Explicit summaries take precedence.
7. **Q7 — Phase-4 conversion implemented; deployment precondition remains:** Legacy EF writes normalize to UTC; backfill explicitly interprets old timestamps as UTC into TIMESTAMPTZ. UTC/Auckland/New York session tests, including DST-boundary timestamps, preserve instants. Before real rollout, verify representative values/manual-import history against this assumption; stop if any source was stored as non-UTC wall time. New shared reads/writes remain UTC.
8. **Q8 — Resolved: live rollover with guaranteed no writes:** The user guarantees no writes to affected content during rollover. Use a simple transactional backfill and staged live rollout, keeping old reads valid until old pods retire. No dual writes, write synchronization, request-blocking feature, or writer-handoff subsystem. Record the operational no-write interval, verify migration serialization/retry and read continuity, then resume normal writes on shared storage. Retaining legacy HTTP adapters is distinct from retaining old binaries/storage.
9. **Q9 — Resolved: legacy category projection:** The user confirms only demos have been used. Legacy Event responses always project `Demo` with existing serialization; adapters accept but ignore submitted category values. No category storage or category field in the new model/API. Keep DTO/enum types only where needed for the old wire contract. Non-Demo category round trips are an explicitly approved compatibility exception.
