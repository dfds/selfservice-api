# Content model and API contract

Status: Phases 2–4, [demo retirement](SPEC-retire-demo-recordings.md), and the [signup compatibility correction](SPEC-event-signup-compatibility.md) are implemented locally. Unused recording CRUD/table/bridge are retired; frontend-used signup/profile/settings contracts remain alongside canonical APIs. No retained environment has been migrated/deployed.

## 1. Shared content model

One `ContentItem` model/table for every type, with related attachment records. No separate News/Event/Release Note persistence models.

| Field | Type | Ownership / meaning |
| --- | --- | --- |
| `Id` | UUID | Server-generated; existing IDs preserved during migration. |
| `Type` | `News`, `Event`, `ReleaseNote` | Required on new API creation. Immutable after creation. |
| `Title` | string | User-authored title. |
| `Content` | string | Complete user-authored body, preserving the existing rich-content format. |
| `Date` | date/time | News expiry, Event occurrence, or Release Note release date, according to `Type`. |
| `Status` | `Draft`, `Published` | Defaults to Draft on new `/content` creation; may be set explicitly. |
| `FrontpageSummary` | nullable string | Optional even when highlighted. |
| `IsHighlighted` | boolean | Defaults to false. At most one true across all types. |
| `CreatedAt` | date/time | Server-owned; immutable. |
| `CreatedBy` | user identifier | Server-owned; immutable. |
| `ModifiedAt` | date/time | Server-owned; updated when content or managed relationships/state change. |
| `ModifiedBy` | user identifier | Server-owned; actor responsible for the last change. |

Initialize modification metadata to creation metadata for new records using `SystemTime`. New API dates must include a UTC offset and are normalized to UTC; new tables use `TIMESTAMPTZ` with the existing `ForceUtcKind` converter. Legacy timezone interpretation remains main-spec Q7 for the later data migration.

There is no `IsActive`, event category, version, revision history, publication date, or separate expiry/occurrence/release field. Publication is independent of `Date`.

### Attachments

`ContentAttachment` fields: `Id`, `ContentItemId`, `Url`, `AttachmentType`, optional `Description`, and `CreatedAt`. Keep attachment categories (`Document`, `Recording`, `Image`, `Other`); they are not the removed Event categories. These are URL links, not binary uploads.

The API nests attachments under content; no separate attachment endpoints are needed initially. Parent/creation metadata is server-owned. Validate ownership of every existing attachment ID on updates.

### Highlight rules

- Only Published items can be highlighted. Returning an item to Draft clears its highlight.
- `isHighlighted: true` replaces the previous selection atomically; false clears only the target item's selection.
- Use a non-whitespace summary if provided, otherwise the **entire current `Content`**, without truncation/generated text or overwriting the optional stored summary.
- A missing summary does not prevent highlighting. Passing `Date` does not clear or hide the highlight.
- These rules apply to all types and both the new API and legacy adapters.

## 2. New endpoints

Implemented new endpoints (legacy wire contracts are retained by the phase-3 adapters):

| Method | Route | Request / result |
| --- | --- | --- |
| `GET` | `/content` | Optional `type` and `status` filters; `200` with `{ "items": [...], "_links": { ... } }`. |
| `POST` | `/content` | Create one item; `201` with the item and `Location: /content/{id}`. |
| `GET` | `/content/{id}` | `200` with one item, or `404` when absent or not visible. |
| `PATCH` | `/content/{id}` | Update supplied fields, including publication/highlighting; `200` with the updated item. |
| `DELETE` | `/content/{id}` | Delete item and attachment records; `204`, or `404` for an absent item. |
| `GET` | `/content/highlighted` | `200` with the published highlighted item of any type; `204` if none exists. |

Constrain `{id}` to UUID syntax so `/content/highlighted` is unambiguous. No dedicated publish/unpublish/highlight actions are needed on the new API. Existing legacy actions are retained separately.

### Response shape

CamelCase property names and string enum values, consistent with OpenAPI:

```json
{
  "id": "ef2f1e88-67b0-45cf-94ab-98574b3a5b88",
  "type": "Event",
  "title": "Platform demo",
  "content": "The complete content body.",
  "date": "2026-06-15T14:30:00Z",
  "status": "Published",
  "frontpageSummary": null,
  "isHighlighted": true,
  "attachments": [],
  "createdAt": "2026-06-01T10:00:00Z",
  "createdBy": "user-identifier",
  "modifiedAt": "2026-06-01T10:00:00Z",
  "modifiedBy": "user-identifier",
  "_links": {
    "self": {
      "href": "https://api.example.com/content/ef2f1e88-67b0-45cf-94ab-98574b3a5b88",
      "rel": "self",
      "allow": ["GET", "PATCH", "DELETE"]
    }
  }
}
```

This example is the normal item-read shape, not migrated timezone conversion. Normal list/detail/create/update responses return the optional authored `frontpageSummary`. `GET /content/highlighted` uses the same shape but returns the effective summary in `frontpageSummary`: the authored non-whitespace summary or the complete current `content`. It does not populate/change the stored summary. Use normal detail/PATCH for editing the authored value.

### HATEOAS links

Content responses follow the existing `_links` / `ResourceLink` convention, generated by `ApiResourceFactory`:

- Every item in list/detail/create/update/highlighted responses has a canonical `self` link to `/content/{id}`. `allow` includes GET, plus PATCH and DELETE independently when the caller has the corresponding permission for the stored type. The example above represents a manager; readers receive only GET.
- Collections have `self` and `highlighted` links. Collection `self` preserves supplied type/status filters and permits GET. POST is advertised when the caller can create the filtered type, or at least one type for an unfiltered list. POST still requires a body with `type`; filters are not creation defaults and the service authorizes the requested type.
- The collection `highlighted` link targets `/content/highlighted` with GET, even when there is no selection (204). A highlighted item's `self` points to its canonical detail for reading/editing the authored summary.
- Link URLs are generated from the HTTP request context, not hardcoded. Links are additive; existing fields, routes, status codes, and legacy contracts remain unchanged. `allow` is discovery metadata, not a replacement for server-side authorization.

### Create request

Writable fields: `type`, `title`, `content`, `date`, optional `status`, optional `frontpageSummary`, optional `isHighlighted`, optional `attachments`.

Require a valid type, non-whitespace title/content, and a valid offset-bearing date even for Draft creation. Omitted status defaults to Draft; omitted highlight defaults false; omitted attachments defaults to an empty collection. A create request selecting both Published and highlighted is valid. Server-generated IDs and audit fields are not writable.

### Update request

Writable fields: `title`, `content`, `date`, `status`, `frontpageSummary`, `isHighlighted`, and `attachments`. No type/ID/audit mutation.

Implemented partial-update semantics:

- Omitted field: unchanged. Do not apply creation defaults on update.
- Explicit `frontpageSummary: null`: clear the authored summary; highlighted presentation then falls back to content.
- `attachments` omitted: unchanged; `[]`: remove all; supplied list: reconcile by attachment ID, adding entries without IDs. Null collection: validation error.
- Supplied invalid enum/null for a non-nullable field: validation error, not a default value.
- Validate the resulting item and attachment ownership before saving anything. If final status is Draft and the request explicitly asks to highlight, reject; ordinary unpublishing clears any existing highlight.

## 3. Authorization and query behavior

Authentication is required. Reuse per-type management permissions rather than introducing a new general content-admin role implicitly. On creation authorize the requested type; for existing items authorize their stored type, never a caller's claimed type.

Managers may see drafts of types they manage; other readers see Published only. List default: all content the caller may read; explicit filters narrow that set, never expand permissions. An explicit Draft filter for types the caller cannot manage returns an empty set, not private data. Missing/inaccessible detail returns `404`.

Create/update/delete use the existing corresponding type-specific permissions. Draft visibility uses any create/update/delete permission for that type; the existing Release Note active-toggle and dedicated draft-listing permissions also allow reading Release Note drafts. It does not grant create/update/delete rights. No new role or permission namespace is added.

The unified list does not implicitly discard expired News or past Events: `Date` has different meanings. Default order is `CreatedAt` descending with `Id` as a stable tiebreaker; legacy relevant/upcoming/release lists keep their specific date filters/order. Pagination is not added as part of this initial contract unless separately agreed.

Responses use `400` with ASP.NET `ProblemDetails` for invalid input, `401` unauthenticated, `403` with `ProblemDetails` for forbidden mutations, and `404` for missing/inaccessible detail. JSON requests reject unknown fields, numeric enum tokens, readonly identity/type/audit mutation, and explicit null for non-nullable PATCH fields. Attachment URLs must be absolute HTTP(S) links; they are not fetched by the API.

## 4. Legacy compatibility adapters — phase 3

Existing `/news`, `/events`, and `/release-notes` retain their frontend contracts through adapters over the shared model/service:

- Legacy News/Events create Published content; Release Notes honor existing `isActive` input/defaults.
- Old body/date field names, envelopes, methods, codes, links, queries, updates, and action routes remain usable.
- `isActive` maps to/from shared status; legacy Event category always projects `Demo` and incoming category values are ignored.
- No frontend deployment is required. Do not expose new DTOs by replacing legacy response types.

Phase 3 routes all three legacy families through `LegacyNewsAdapter`, `LegacyEventAdapter`, and `LegacyReleaseNoteAdapter` into `IContentService`. Detached legacy views feed the existing resource factory, so wire DTOs and action links remain unchanged. The views are never saved to old entity sets. Both API surfaces now operate on the same IDs/rows, attachments, publication state, and global highlight.

Compatibility details verified by tests:

- Old News/Event POST create returns 200 with Published content; Release Note POST returns 200 and honors `isActive` (omitted means Draft). Release Note PUT still returns 204 and does not change publication from `isActive` in its request.
- News ignores blank title/body updates, preserves omitted dates, and retains its prior behavior of clearing an omitted `frontpageSummary`. Shared attachments, which old News requests cannot represent, are preserved.
- Event updates ignore blank title/body, preserve omitted attachments, retain ID-only attachment entries, retain an existing description for null descriptions, and reconcile a supplied array. An empty array removes all attachments. Mapping/ownership validation and mutation run inside the same shared transaction; invalid/foreign attachments cannot partially edit content.
- `/news/{id}/highlight` toggles atomically against the cross-type slot. `/release-notes/{id}/toggle-active` uses its existing dedicated permission, toggles shared status, and clears highlighting on return to Draft. Neither creates revision history.
- News relevance uses the UTC calendar expiry boundary and ascending expiry order. Events use the exact occurrence instant, five-item upcoming limit, and latest published held Event. Release Notes retain descending release-date ordering and future-date visibility; `includeDrafts` is still controlled by parameter presence and its dedicated permission.
- Legacy routes check the stored content type under the mutation lock before changing anything. Missing/wrong-type IDs return 404. Forbidden legacy mutations retain 401 responses rather than adopting the new API's 403.
- Draft visibility follows the previously agreed manager/reader policy in both APIs. Ordinary readers now receive 404 for legacy Release Note draft detail; this deliberately closes the old draft-detail exposure. Managers and dedicated draft-list readers can still read drafts. Drafts are excluded from specialized feeds.
- A draft-highlight request or invalid Event attachment request returns 400 with no partial writes. No hidden publication or fabricated content is used to satisfy a request.

**Retirement with compatibility:** unused `/demos` recording CRUD is removed, but `GET /demos/signups` remains alongside `/events/signups`, using the same service/admin-only rule and route-specific self links. `/me` keeps its legacy `signedUpForDemos` profile field. New `GET /me/settings` returns only `signedUpForEvents`; `POST /me/settings` accepts either alias, rejects contradictory/invalid consent, and writes one canonical preference. Current portal changes are reverted. Bulk JSON-key cleanup is a deferred post-rollout operation so old binaries can still read their stored key during replacement. See the compatibility delta.

**Deployment boundary:** Phase 4 adds the one-time backfill `20261113120000_backfill-content.sql`, preserving old tables/history. It is tested in disposable databases, not applied to retained data. Shared CSVs use canonical content. The demo-creation bridge was subsequently removed by the retirement delta; former demo IDs/attachments remain in the shared Event seeds. Read the [migration/rollover notes](../docs/content-migration.md) before phase 5; real UTC assumptions, backup/recovery readiness, and rollout approval remain to verify.

Actual retained-data rollout and obsolete-storage cleanup follow in later phases. Live rollover has the user-guaranteed no-content-write interval; no rollover dual-write feature is planned. Runtime shared-content mutations use a PostgreSQL transaction-level advisory lock for global highlight consistency; that is not rollover synchronization.

## Phase-2 verification and sources

Tests cover domain rules, SQLite mappings, authenticated API flows, per-type authorization, PATCH null/omission semantics, readonly input rejection, summary fallback, UTC offsets, OpenAPI enum consistency, and PostgreSQL uniqueness/concurrent highlighting/rollback/cascading. `make tests` runs both the unit/API suite and disposable PostgreSQL integration suite; `dotnet csharpier --check .` checks formatting. No existing tests are removed or suppressed.

Framework patterns were checked against official documentation:

- [EF Core transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions): the existing transactional aspect encloses highlight clearing and final SaveChanges in one transaction.
- [ExecuteUpdate tracking/transactions](https://learn.microsoft.com/en-us/ef/core/saving/execute-insert-update-delete): immediate highlight clearing is ordered before setting the new row and tracked entities are kept consistent.
- [EF one-to-many relationships](https://learn.microsoft.com/en-us/ef/core/modeling/relationships/one-to-many): content owns attachment records with cascading deletion.
- [ASP.NET model validation](https://learn.microsoft.com/en-us/aspnet/core/mvc/models/validation?view=aspnetcore-8.0): explicitly check ModelState because the project's automatic invalid-model filter is suppressed.
- [JSON enum converters](https://learn.microsoft.com/en-us/dotnet/api/system.text.json.serialization.jsonstringenumconverter-1?view=net-8.0): type-specific converters precede the existing generic converter so legacy enums stay unchanged.
- [PostgreSQL advisory locks](https://www.postgresql.org/docs/current/explicit-locking.html#ADVISORY-LOCKS): a transaction-level lock serializes the shared highlight cycle, including its empty state, and releases on commit/rollback.

Final phase-2 verification: `make tests` passed 903 unit/repository/API tests and 19 PostgreSQL integration tests, with no failures/skips; build had zero warnings/errors. Full CSharpier and diff whitespace checks passed. There are 48 new tests; a published-only guard mutation was caught by six domain tests and restored before final verification.

Application rollback for this additive phase can leave the new tables in place; it does not require dropping existing or new data. Do not delete new tables after they contain content without a separately approved recovery plan. Actual data migration/cleanup remains later work.

## Phase-3 verification

Six characterization cases passed against the original endpoints before adapter changes. Cross-API tests then failed against old storage and passed after adaptation. The existing two Release Note link-permission tests retain their assertions with shared-storage fixtures.

`make tests` passed 930 unit/repository/API tests and 20 PostgreSQL integration tests (27 new non-integration cases and one new PostgreSQL case in phase 3). PostgreSQL verifies that a legacy highlight toggle and a new-API highlight update concurrently select exactly one global winner and retain audit attribution. Temporarily removing the mutation type guard caused all three wrong-type regression cases to fail; restoring it made them pass.

No existing-data migration, deployment, old-table deletion, or unrelated background-job change was performed during phase 3.

## Phase-4 migration and demo integration

The one-time backfill is now implemented and rehearsed; see the [rollover notes](../docs/content-migration.md). It preserves source IDs, current values, attachment relationships, publication state, and independent metadata fallbacks; copies no history/version data; and leaves legacy tables/history intact. UTC conversion is explicit and independent of the database session timezone, based on the old EF write path. Real representative dates/manual-import history still require deployment review.

Legacy `/demos` creation now commits a Published shared Event and URL attachments atomically with the demo, using the same stable ID and original creation attribution. The internal domain factory accepts the server-owned demo ID; HTTP request IDs remain readonly/rejected. This bridge preserves the demo endpoint's existing authorization rather than requiring additional Event-management permission. Update/delete synchronization remains unchanged.

Fresh shared seeds contain all three types, including Published/Draft release examples. The old 12 content seeds and 10 attachment IDs/text/URLs/dates are retained in the new files, with no duplicate historical demo conversion.

Verification: 933 unit/repository/API tests and 32 PostgreSQL tests passed (15 new phase-4 cases). Tests cover conflicts, late-failure rollback/corrected retry, timezone variation, metadata fallbacks, operational SQL, seeded API reads, stable demo identity, and transaction rollback. A separate disposable pgup rehearsal backfilled populated sources and skipped the recorded migration on a second invocation.

No retained database was migrated or deployed. Phase 5 still owns real-environment data/backup checks, rollout, and recovery verification; phase 6 owns remaining obsolete-content cleanup.

## Superseding follow-up: event signups without DemoRecording

The user subsequently approved retiring DemoRecording entirely. The phase-4 bridge and its recording-only tests are removed; historical results above remain the record of that earlier phase. Canonical Event/content rows and links remain available. Guarded retirement is specified in [SPEC-retire-demo-recordings.md](SPEC-retire-demo-recordings.md); the later [compatibility delta](SPEC-event-signup-compatibility.md) preserves frontend-used routes/fields, restores API-first rollout, and defers old-key cleanup. Its requirements supersede the earlier breaking signup rename.
