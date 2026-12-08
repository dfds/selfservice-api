# Intent: Content consolidation

Status: Confirmed by the user. Phases 2–4, demo retirement, and the signup compatibility correction are implemented locally. The current portal remains unchanged; legacy signup/profile/write contracts are preserved. No retained environment has been migrated/deployed.

## Outcome

Consolidate News, Events, and Release Notes into one database model, distinguished by a content-type column. Share content management and metadata rather than maintaining three implementations.

## Shared data and behavior

- Title, content, and attachments.
- Optional frontpage summary for every type, including highlighted items. When highlighted content has no non-whitespace summary, use its entire body/content as the frontpage fallback, without truncation or generated text. This supersedes the earlier requirement to enter a summary before highlighting; the fallback does not require overwriting the optional stored summary.
- Draft/Published state, without an `IsActive` field in storage or the new API models. Content created through the new `/content` API defaults to Draft for all three types. Authorized managers can explicitly set `status: Published` or `status: Draft` through its normal create/update endpoints; it needs no dedicated publish/unpublish routes. Legacy News/Event creation remains Published; legacy Release Note creation maps its existing `isActive` input to Published/Draft. Compatibility adapters retain old publication actions and omitted-field behavior.
- `CreatedBy`, `CreatedAt`, `ModifiedBy`, and `ModifiedAt`.
- One `Date` field whose meaning depends on type:
  - News: relevance expiry.
  - Event: occurrence date/time.
  - Release Note: release date.
- At most one highlighted item across all three types, retrieved through one cross-type read endpoint: `GET /content/highlighted`. The new `/content` route family provides management of all three types; existing route families remain as frontend-compatible adapters.
- In the new `/content` API, authorized managers set `isHighlighted` through normal create/update requests, without dedicated highlight actions. Setting it to `true` atomically replaces the previous highlight; `false` clears this item's highlight.
- Only published items may be highlighted. Returning an item to draft clears its highlight. Passing `Date` does not clear or hide highlighting: the selection remains until explicitly cleared, replaced, returned to Draft, or deleted. `Date` still governs type-specific lists.
- Users who can manage a content type can view its drafts in lists and by ID. Ordinary readers can view only published items.

## Cleanup

- Remove event categories (`Demo`, `Workshop`, `Informational`, `Other`) from the new model/API. Only demos have been used: legacy Events always return the category `Demo` in the existing wire format and accept but ignore incoming category values. Keep compatibility DTO/enum types as needed, but no category storage or new-model field.
- Remove revision-history models, writing logic, and version counters.
- Drop the existing `ReleaseNoteHistory` table and its stored data. The user explicitly approved this data deletion.
- Keep creator and last-modifier attribution; these are ordinary metadata, not revision history.

## Compatibility

Create a new `/content` API for the consolidated model and shared management. Keep the existing News, Events, and Release Notes APIs working against shared storage **without changing their contract with the current frontend**. Preserve their request/response shapes, routes/actions, links, status codes, and type-specific retrieval behavior through adapters; do not retain separate persisted content models or duplicate business logic.

This explicitly supersedes the earlier permission to break the existing frontend contract. Fields such as `isActive` remain in legacy DTOs as projections of the shared state, not as fields in the new model/API. Keep `/toggle-active` and the old News highlight action for legacy consumers. The backend must be releasable independently, without a frontend deployment.

Legacy creation-state mapping is confirmed. Legacy category compatibility is resolved by projecting `Demo`. Summary-less highlights, whether existing or created through either API, use the full body/content fallback for every type; do not clear highlighting or reject a request solely because its summary is absent. Do not silently break old clients or invent legacy values. Frontend migration to `/content` and eventual removal of the legacy APIs are separate future work.

## Superseding demo retirement decision

The user approved removing DemoRecording storage and unused CRUD, then clarified that frontend-used contracts must remain. Keep `/demos/signups` over the same service as `/events/signups`; keep legacy `/me` JSON `signedUpForDemos` and accept legacy settings writes. Domain/new storage uses only `SignedUpForEvents`; new `GET /me/settings` returns the canonical shape. Existing stored legacy keys remain readable until post-rollout cleanup. Shared Event IDs/links and the unchanged portal remain intact; no frontend deployment is required.

## Migration visibility

Preserve existing publication state: existing News and Events become Published; Release Notes with `IsActive = true` become Published and those with `IsActive = false` become Draft. The new Draft default applies only to creation through `/content`, not legacy creation or migrated records. This publication mapping does not change the existing type-specific date filtering.

Preserve recorded modification metadata. For missing values only, migrate `ModifiedAt` from `CreatedAt` and `ModifiedBy` from `CreatedBy`. These are documented fallbacks, not evidence that the creator performed an unrecorded edit.

## Rollout

Perform the migration live, with no planned maintenance window or material user-visible interruption. The user guarantees no writes to the affected content during rollover; treat this as an operational precondition, not merely a low-traffic estimate. With the small dataset, use a simple transactional backfill and staged deployment. Do not build dual writes, temporary write synchronization, or a writer-handoff subsystem for this rollover. Old reads must remain compatible until old pods are retired; keep destructive cleanup separate. Normal writes resume against shared storage after cutover.

## Success

One persisted content model and shared management behavior serve the new `/content` API and the existing compatible route families without losing current content, attachment relationships, or required type-specific retrieval behavior. The unchanged frontend continues to work after a backend-only release.

## Out of scope

- Frontend changes; the earlier two signup-reference edits are reverted and migration to new contracts is deferred.
- Email-campaign consolidation.
- Revision browsing, revision restoration, or a replacement history system.

## Downstream artifacts

First step: define and review the new content model and `/content` endpoints, before implementing migrations or legacy adapters.

- [Content model and API contract](../../spec/content-api-contract.md)
- [Demo retirement and event subscriptions](../../spec/SPEC-retire-demo-recordings.md)
- [Frontend signup compatibility](../../spec/SPEC-event-signup-compatibility.md)
- [Migration preparation and rollover notes](../content-migration.md)
- [Draft specification](../../spec/SPEC-content-consolidation.md)
- [Provisional implementation plan](../../tasks/plan.md)
- [Provisional task checklist](../../tasks/todo.md)
