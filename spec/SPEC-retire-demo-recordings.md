# Spec delta: Retire demo recordings and rename event subscriptions

Status: Implemented locally; not deployed. DemoRecording CRUD/storage remain retired. The later [signup compatibility correction](SPEC-event-signup-compatibility.md) supersedes removal of the frontend-used signup route/profile field and defers bulk JSON-key cleanup. Core legacy content contracts remain unchanged.

## Confirmed outcome

- Remove `DemoRecording` storage, model/ID, CRUD controller/DTOs, repository/service, registrations, obsolete permissions, and seed file.
- Remove unused `/demos` recording CRUD, but retain `/demos/signups` as a compatibility alias over the same service as `/events/signups`.
- Expose signup lookup as `GET /events/signups`, retaining the existing admin-only authorization and `{ items, _links.self }` shape.
- Use canonical domain/storage `SignedUpForEvents` / `signedUpForEvents`. Preserve `signedUpForDemos` in legacy `/me` JSON and accept legacy writes through an HTTP adapter. New `GET /me/settings` returns only the canonical preference. No duplicated stored flags.
- Preserve opt-ins, opt-outs, unrelated member settings, current shared Event content, IDs, and attachments.
- Keep the existing portal unchanged. The two earlier signup-reference edits have been reverted; frontend migration to canonical reads/routes is later work.

## Implementation

`EventSignupService` reads member `SignedUpForEvents` values; the Event controller exposes the new route. It reuses the old signup-list access check (`CanSynchronizeAwsECRAndDatabaseECR`) rather than granting email-list access to every Event editor. The `/me` profile keeps its old JSON preference name; new `/me/settings` reads expose event naming. Separate blobs prevent old clients from sending contradictory aliases after copying their profile settings.

The unshipped startup rename has been moved to post-rollout `db/operations/rename-event-signups.sql`; it changes JSONB without reconstructing the settings blob after old API instances retire:

- Move old true/false values to the canonical key and remove the old key.
- If the canonical key already exists, preserve it, including explicit false.
- Leave members without the old key unchanged.
- Preserve every other property, including seen release-note IDs and unknown nested settings.
- Refuse a non-boolean effective preference instead of guessing consent. Validation occurs before UPDATE.
- The rename is safe to repeat; the normal migration runner also records it once.

`20261114121000_remove-demo-recordings.sql` runs after content backfill, independently of deferred preference cleanup:

- Refuse removal if any legacy demo ID lacks a shared `ContentItem` of type Event. Missing/wrong-type representations require explicit reconciliation.
- Preserve canonical content/attachment rows. Do not copy DemoRecording data again or overwrite Event content with divergent old duplicate metadata.
- Delete only the three obsolete `system-admin` create/update/delete-demo-recording grants. Other permissions/namespaces remain untouched.
- Drop `DemoRecording` without CASCADE, so unexpected dependencies cause a safe failure.
- pgup encloses pending startup migrations/markers in one transaction; failed retirement does not leave a half-applied backfill. Deferred preference cleanup is a separate idempotent operation, not a startup migration.

The runtime bridge and its now-unused domain factory ID override have been removed. The two former demo IDs remain in shared seeds and are still readable through `/content` and `/events`; old historical migrations are unchanged so upgrades/fresh creation retain a valid migration chain.

## Breaking-change boundary

The corrected rollout requires **no frontend deployment**. Old/new signup URLs share one service/access policy, and legacy profile/settings payloads map to the canonical domain preference. API-first rollout leaves the current portal usable.

New code reads old/new stored keys; normal writes persist only the canonical key. Keep settings writes quiet while old/new API binaries coexist, and do not run bulk old-key cleanup until old binaries retire. After that, old and new HTTP clients can continue writing normally. Conflicting/invalid alias payloads fail with 400 before changing consent.

The DemoRecording drop is a separately approved destructive exception to deferred phase-6 cleanup. No Event/News/Release Note/history table is dropped here. Backup/restore review is required before production: after dropping the table, reverting old binaries cannot restore `/demos` storage, and old binaries do not understand canonical-only preference data written by new code or the post-rollout cleanup. Any rollback must account for both schema and JSON data, not just application images.

## Verification

- API tests cover opted-in responses/access checks and self links for both signup URLs, legacy profile/write compatibility, canonical settings reads/storage, Swagger schemas, and 404 for unused retired recording routes.
- PostgreSQL tests cover true/false/default/mixed-key migration, preservation of other settings, malformed preference refusal, repeat execution, guarded table removal, and preservation of content/attachments/unrelated permissions.
- Seed verification retains the old demo Event identities while checking that DemoRecording is absent.
- Four obsolete recording-service tests and three phase-4 bridge tests were removed with the retired feature, not skipped to hide failures. Their replacement is negative-route/schema tests and preserved-content/consent tests; shared-content regression coverage remains.
- The earlier portal build passed, but those two source edits are now reverted to preserve the unchanged frontend. No dependencies/lockfiles or user-owned untracked portal files are changed; no browser runtime verification is claimed.

Original retirement verification (before the later compatibility correction): `make tests` passed 931 unit/API/repository tests and 38 PostgreSQL tests, with zero failures/skips and zero build warnings/errors. Eleven new cases (five API and six PostgreSQL) replace seven obsolete recording/bridge cases. Temporarily disabling canonical-key precedence made the preference-preservation case fail; the correct branch was restored before final verification.

`dotnet csharpier --check .`, diff/seed/documentation checks, and targeted portal Prettier checks passed. `npm run build` in the portal's `src/` directory passed with a bundle-size warning. No browser runtime test or real environment migration/deployment has been performed.

## Source

[PostgreSQL JSONB operators](https://www.postgresql.org/docs/current/functions-json.html): key existence, key deletion, JSONB concatenation, and `jsonb_build_object` underpin the non-destructive preference-key rename.
