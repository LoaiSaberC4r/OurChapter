# OurChapter v1 API

[Generated OpenAPI](openapi-v1.json) enumerates the HTTP methods, routes, path and query parameters, and JSON schemas. The [operation table](Operations.md) pairs each method with its authorization requirement. Regenerate the snapshot from the WebApplicationFactory startup test using OC_OPENAPI. The test server address in the snapshot is illustrative. The running host serves /openapi/v1.json.

All business routes use /api/v1. Use JSON and a bearer access token. The unauthenticated exceptions are registration, login, refresh, verification and reset. No cookie sessions. Dates use YYYY-MM-DD, instants include an offset, IDs are UUIDs. The Accept-Language header selects ar or en for platform errors. User text stays unchanged. Use /locale for the account preference, time zone and text direction.

## Result conventions

A successful mutation may return 200 without a body. Receipt responses contain id and version. Registration, exports and privacy review return 202. Follow the Location header for export status. Stream endpoints return the stored MIME type, ZIP, PDF or PNG and support byte ranges. There are no unsigned object URLs. Problem responses carry status, title, code and traceId. The X-Correlation-ID header matches the trace identifier. Validation failures use 400. Invalid authentication gives 401. Policy, privacy or membership restrictions give 403 or an opaque 404. Stale writes, exhausted memberships, uniqueness violations and unmet dependencies give 409. Oversized uploads give 413. Throttling gives 429. Missing required configuration may give 503. Unexpected failures return 500 without details.

## Workflow rules

| Routes | Inputs and behavior |
|---|---|
| auth/register, auth/verify, auth/reset | Valid mailbox of up to 256 characters, password 12–128, language en or ar. Request a challenge or confirm using email and code. Reset confirmation includes newPassword. Requests avoid returning a user lookup result. |
| auth/login, auth/refresh, auth/logout | Login accepts password, optional secondFactor, remember and a device label of up to 160 characters. Replace the refresh token after every successful rotation. Reuse invalidates the entire server session. |
| account, account/history, account/sessions | Profile needs a display name of 1–120 characters, valid zone ID, language and notifyEmail flag. History and sessions return the latest 100. DELETE affects only the caller's session. |
| account/email, password, setup, enable, codes, delete | Email confirmation targets the new mailbox. Security actions require current password and an existing second factor when enabled. Setup returns a secret for enrollment. Enable accepts a TOTP and returns recovery codes. Save these once. Deletion starts a hold and signs the user out. |
| space, invitations | Create with a staged ready photo, nonblank name ≤120 and since date. A published category is required. Edits require version. Invite by email, resend invalidates the old token, accept or reject with the opaque token within 72 hours. |
| media/uploads | Submit a JSON array of scope, mime and size. Allowed scopes are personal, staged, shared and capsule. GET the upload id for received bytes. PUT bytes with Content-Length and offset equal to received. A replay at an earlier offset must match its persisted chunk. The last chunk queues processing. |
| media | Inspect the ready library in batches of 50. Request preview=true for derivative bytes or original=true for a download. The capsule scope is never served here. |
| categories | Required name of up to 120 characters, optional shared photo, integer position, hidden flag, version for edits. Hidden entries remain associated. No subcategories. |
| memories | Required title ≤200, date, 1–500 distinct photos and 1–100 distinct categories. Multiple photos require an explicit matching primary. Description ≤20,000 and location ≤500. Up to 100 tags, HTTPS links and extras each. Replace content with the current version in the query. |
| memories, books/automatic | Filter by search, category, tag, location, from, until, offset and limit of 1–100. Gallery, timeline, category and book views use live memory rows. Book order is chronological. |
| books, quick, duplicate | A unique operation ID is required for creation and edits. Quick import accepts 1–500 distinct visible memory IDs and snapshots their primary photos and titles. Filter the library by draft. |
| books/{id}/canvas, pages, chapters | PUT the complete ordered design or a page with its zero-based position. Reuse a page ID to move or replace it. Chapter grouping follows page order. Bounds and rendering rules are below. |
| layout, revisions, undo, redo, finalize, reopen | Pass version and operation. Layout takes a published catalogId. Templates append a page or replace the supplied page ID. Themes apply background, text color and font. Finalize requires a page. Undo can only traverse the current author's head. Redo is single-step. Reconnect with revisions?after=number and reload the current book. |
| interactions | Target resource memory or book. Kinds are comment, reaction, favorite and shared-favorite. Comment body ≤4000, reaction ≤32. A parent must be a comment on the same resource. GET pages of 50. Personal favorites are visible only to their owner. |
| exports | Supply a new operation and kind personal, world, memory, category or pdf. A target UUID is required for scoped resources. Print settings support A4, A5 or square, landscape, highQuality and page IDs. The worker resolves the saved book revision. Files expire after 24 hours. DELETE revokes access. |
| qr | Issue for a visible memory, book or shared media ID, scale 2–20. GET resolves only after live authorization. The PNG encodes the HTTPS platform endpoint. DELETE revokes the reference. |
| capsules | A draft specifies a partner recipient, title, optional description, opens, letter and up to 100 media, memory and book IDs each. Capsule uploads must be owned, ready audio or video. Seal a future date with version. Draft contents are author-only. After sealing only the recipient may access them at or after opens. |
| journey | Stats use the account time zone. Discovery modes are today, anniversary, special, year with year, or location with location. Pages contain up to 50 rows. |
| notifications | Read batches of 50 with optional unread filter. Mark one notice read. Push consent accepts only configured HTTPS hosts and valid-length subscription keys. Subscription registration does not deliver web push. |
| deleted | POST kind memory, book or media, target and current version. Use the resulting deletion ID for request, approve, reject and restore. Use the current deletion version for each decision. Both partners must approve a purge before 30 days. References may block cleanup. |
| privacy | POST kind and target for review. Shared access is restricted during review. Use account/delete for the separate account workflow. |
| catalog, admin | Public-to-members catalog excludes settings. Approved operator claims are documented in the operation table. Catalog inputs include English and Arabic labels ≤120, kind, optional definition ≤65,536 and published flag. Update with version. Admin account and audit pages have limits of 50 and 100 respectively. |

## Canvas schema 1

A design has a title, optional cover and soundtrack IDs, optional theme and template labels and at most 500 ordered pages. Each page has an ID, integer width and height in 1–10,000 canvas units, optional chapter, background, audio and transition. Each of up to 500 elements has a unique ID, kind, x, y, width, height and layer. Persist dragging and resizing by submitting the new values. Positions range from −10,000 to 10,000. Sizes must be positive and at most 10,000. Rotation is in degrees from −360 to 360. RGB colors use #RRGGBB. Typography uses sans-serif, serif or monospace, sizes 4–512, and start, center or end alignment. Text is limited to 10,000 characters. Each snapshot is capped at 4 million serialized characters.

Kinds include text, photo, video, audio, frame, sticker, decoration and note. Bind media by shared ID and matching kind. Optional links require HTTPS. Animation names are fade, slide or zoom. Page transitions are fade, turn or slide. Icons, loop and autoplay persist as metadata. Notes are excluded from print. Video uses a preview, and audio a static marker. This is a backend document protocol. No interactive editor or playback client is included.

## Other surfaces

GET /health/live reports process availability. GET /health/ready checks SQL connectivity, migrations and a write probe on private storage. SignalR uses /api/v1/live and requires bearer authentication. Invoke Subscribe with a book ID. Events named changed contain resource ID, version and kind. They are hints to fetch committed state. No query-string access tokens are accepted.
