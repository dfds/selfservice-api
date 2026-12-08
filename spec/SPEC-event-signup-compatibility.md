# Spec delta: Preserve frontend event-signup compatibility

Status: Implemented locally at the user's request; not deployed. Supersedes the route/field-breaking rollout decisions in [demo retirement](SPEC-retire-demo-recordings.md). DemoRecording CRUD/storage remain retired; the signup feature never depended on that table.

## HTTP boundary

| Contract | Behavior |
| --- | --- |
| `GET /demos/signups` | Preserved frontend alias; same items/admin-only access and its own legacy `_links.self` URL. |
| `GET /events/signups` | Canonical route; same service/policy, with the canonical self URL. |
| `GET /me` | Existing profile/settings shape: `personalInformation.userSettings.signedUpForDemos` remains the wire name. Do not also emit the canonical preference in this legacy blob. |
| `GET /me/settings` | New authenticated self-settings read using only `signedUpForEvents`; defaults for an unregistered member, without creating a row on read. |
| `POST /me/settings` | Retains full-settings replacement semantics; accepts either preference alias, maps to one canonical domain value, and persists transactionally for new/existing members. |

Both signup routes delegate to one action helper/service and retain the old subscriber-list access rule. Event editing rights alone do not grant access to email addresses.

Legacy profile and canonical settings reads each return exactly one preference name. This matters because the current portal copies the complete settings blob and changes only the legacy property. Returning both aliases would create conflicting payloads on every opt-out.

If a client explicitly supplies both aliases, they must agree. Conflicting values, explicit null, or non-boolean values return 400 before changing any member data. Do not guess consent from current state or silently let a stale alias override an opt-out. Remaining settings fields retain their existing defaults/full-replacement semantics.

Future clients should fetch `GET /me/settings` and send that canonical shape; do not combine its preference field with a legacy `/me` settings blob. Current portal code remains unchanged.

## One domain/storage preference

- Domain `UserSettings` has only `SignedUpForEvents`; regular writes serialize only `signedUpForEvents`.
- EF reads support old stored `signedUpForDemos` values while rollover/cleanup is pending. An explicitly stored canonical value wins, including false.
- Reading old stored values does not rewrite them. Legacy HTTP writes map to canonical storage; no two independent stored flags are maintained.
- The input alias exists only in `UserSettingsUpdateRequest`; profile compatibility is a JSON property mapping, not a second domain preference.
- The member application service wraps create/update settings persistence in one transaction, including the formerly unsaved first-settings-write path.

## Rollout boundary

The bulk JSON rename was unshipped in this working tree. It is moved out of startup migrations to `db/operations/rename-event-signups.sql`, an idempotent post-rollout cleanup. Do not rename/remove a migration already applied in another environment; review the migration ledger before actual rollout if that situation differs.

Keep existing legacy stored keys readable by old binaries during replacement. New binaries read both formats and serve old/new HTTP contracts. After all old instances retire, run the bulk cleanup under the reviewed operation/runbook; it preserves opt-ins, canonical values, and other JSON fields.

Settings writes still need a quiet interval while old/new API binaries coexist: new writes use the canonical stored key, which old binaries do not understand. Verify that operational condition before real deployment. This does **not** require a frontend deployment or a dual-write mechanism. After all instances are new, either old or future clients can write normally.

DemoRecording's guarded table retirement remains separate and unchanged. `/demos` recording CRUD is not restored; only `/demos/signups` survives. Current Event IDs/links remain canonical.

## Frontend and verification

Only the two prior signup URL/preference edits in the sibling portal repository were reverted. Its tracked diff is empty; user-owned untracked documents are untouched. No portal release is needed for this compatibility fix.

Tests exercise both self links and access rules, raw legacy JSON reads without rewrite, an unchanged-frontend `/me` → modify `signedUpForDemos` → POST cycle including repeated opt-outs, canonical reads/writes, raw single-key persistence, invalid/conflicting alias refusal, and authenticated first-write persistence. Canonical migration tests now load the deferred operation explicitly rather than an old copied startup file.

Final verification: `make tests` passed 947 unit/API/repository tests and 39 PostgreSQL tests, zero failures/skips and zero build warnings/errors. The alias-agreement condition was deliberately inverted; four consent tests failed, and the correct branch was restored before final verification. Startup-ledger coverage confirms the old bulk-rename migration is not automatically applied. The unchanged portal production build passed with a bundle-size warning.

No production deployment, data cleanup, or restore has been executed. Remaining environment-specific rollover/recovery review is still required.

Source: [ASP.NET attribute routing](https://learn.microsoft.com/en-us/aspnet/core/mvc/controllers/routing?view=aspnetcore-8.0) documents absolute action templates for the legacy alias; distinct actions keep self-link generation unambiguous.
