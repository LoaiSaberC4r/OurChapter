# OurChapter v1 API

Start with the [frontend integration guide](Frontend-Integration.md). The v1 inventory retains 203 method/path pairs. Bearer requirements are generated from endpoint metadata. A protected stream may return 200, 206 or 416. Use the declared MIME type and range headers. Responses with private data carry private, no-store. Discard incomplete content after disconnection or authority loss.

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
| me/permissions, me/features | Authenticated read-only capability routes requiring no Couple Space membership or administrative grants. Responses carry `private,no-store`. `me/permissions` projects recognized claims from `AdminPermissions.All` loaded during token validation (`isAdmin` is true iff at least one recognized grant is present). `me/features` evaluates effective `generation`, `import`, and `bulk` availability from published `setting` records using the same shared rules as operation enforcement. |
| account/email, password, setup, enable, disable, recover-factor, codes, delete | Email confirmation targets the new mailbox. Security actions require current password and an existing second factor when enabled. Setup returns a secret for enrollment. Enable accepts a TOTP and returns recovery codes. Save these once. Deletion starts a hold and signs the user out. |
| space, invitations | Create with a staged ready photo, nonblank name ≤120 and optional since, engagement, wedding, specialDate, story, theme and color. A published category is required. Edits require version. Invite by email, resend invalidates the old token, accept or reject with the opaque token within 72 hours. |
| media/uploads | Submit a JSON array of scope, mime and size. Allowed scopes are personal, staged, shared and capsule. GET the upload id for received bytes. PUT bytes with Content-Length and offset equal to received. A replay at an earlier offset must match its persisted chunk. The last chunk queues processing. Use voice=true on audio recordings. Upload at most 20 files with default decimal MB limits of 25 for photos, 500 for video, 100 for audio and 50 for attachments. Status duplicate includes duplicateOf for reuse. Cancel incomplete uploads with DELETE or retry terminal processing failures via POST retry. |
| media | Inspect the ready library in batches of 50. Request preview=true for derivative bytes or original=true for a download. Use playback=true for an MP4 or MP3 derivative. These three flags are mutually exclusive. Inspect dependencies before deleting media. The capsule scope is never served here. |
| categories | Required name of up to 120 characters, optional shared photo, integer position, hidden flag, version for edits. Use an optional description, icon and #RRGGBB color. Hidden entries remain associated and category browsing excludes them. The representative field resolves a shared preview, a copied platform image or the built-in image. Reset applies the original defaults. No subcategories. |
| memories | Required title ≤200, date, 1–100 distinct photos and 1–100 distinct categories. Multiple photos require an explicit matching primary. Description ≤20,000 and location ≤500. Up to 100 tags, HTTPS links and extras each. Replace content with the current version in the query. |
| memories, books/automatic | Filter by search, category, tag, location, creator, favorites, sort (oldest, newest, created, title), from, until, offset and limit of 1–100. Gallery, timeline, category and book views use live memory rows. Book order is chronological. |
| books, quick, duplicate | A unique operation ID is required for creation and edits. Quick import accepts 1–500 distinct visible memory IDs and snapshots their primary photos, titles, descriptions and dates. GET pages/{page}/source previews changes. POST with operation, version, sourceVersion and fields chosen from title, description, date and primary. The source remains independent. Filter the library by draft. |
| books/{id}/canvas, pages, chapters | PUT the complete ordered design or a page with its zero-based position. Reuse a page ID to move or replace it. Chapter grouping follows page order. To change size or orientation on a populated design, render the proposed format using books/{id}/preview and wait for ready. Supply its export ID as layoutPreview on the canvas update or revision restore. All proposed pages must match the preview. Save content changes separately. An expired, revoked, incomplete or mismatched preview gives 409 and print.preview. |
| layout, revisions, undo, redo, finalize, reopen | Pass version and operation. Layout takes a published catalogId. Templates append a page or replace the supplied page ID. Themes apply background, text color and font. Finalize requires a page. Undo can only traverse the current author's head. Redo follows the consecutive edits that author undid, in order. Saving a new edit, finalizing or reopening clears the redo history. Reusing an operation for a different action returns 409. Reconnect with revisions?after=number and reload the current book. |
| interactions | Target resource memory or book. Kinds are comment, reaction, favorite and shared-favorite. Comment body ≤4000, reaction ≤32. A parent must be a comment on the same resource. GET pages of 50. Personal favorites are visible only to their owner. |
| exports | Supply a new operation and kind personal, world, memory, category, activity or pdf. A target UUID is required for scoped resources. Print settings support A4, A5 or square, landscape, highQuality, pageNumbers and page IDs. Set revision to export a particular version. POST books/{id}/preview queues a rendered PDF with the requested size or a single selected page. The worker resolves the saved book revision. Files expire after 24 hours. DELETE revokes access. |
| qr | Issue for a visible memory, category, book or shared media ID, gallery (space ID), or HTTPS external destination (empty target UUID). Scale 2–20. Dark RGB colors are supported. GET resolves only after live authorization. The PNG encodes the HTTPS platform endpoint. DELETE revokes the reference. |
| capsules | A draft specifies the partner ID and optional both=true, title, optional description, opens, letter and up to 100 media, memory and book IDs each. Capsule uploads must be owned, ready audio or video. An optional image is a capsule photo ID. Replace the draft via PUT with version before sealing. Seal a future date with version. Draft contents are author-only. After sealing only the selected recipients may access them at or after opens. |
| journey | Stats use the account time zone. Discovery modes are today, anniversary, engagement, wedding, special, year with year, or location with location. Pages contain up to 50 rows. GET journey/review/{year} returns a chronological retrospective with monthly totals. |
| notifications | Read batches of 50 with optional unread filter. GET notifications/{id}/target returns an authorized kind with an optional id or day for navigation. Missing, muted or unavailable targets give 404. Fetch the resource through its ordinary authorized route. Read the unread count, mark individual notices or all notices read, or dismiss one. Account preferences accept a muted event list. Security alerts cannot be muted. Muted event names include book, memory, date, rediscovery, capsule, comment, reaction and joined. Push consent accepts only configured HTTPS hosts and valid-length subscription keys. The worker queues generic encrypted alerts for subscribed browsers. |
| deleted | POST kind memory, category, book, media or space, target and current version. Use the resulting deletion ID for request, approve, reject and restore. Use the current deletion version for each decision. Both partners must approve a purge before 30 days. Category deletion accepts replacement for memories that would lose their last category. Two distinct approvals restrict the space immediately and queue erasure after 30 days. The worker rechecks both approvals. |
| privacy | POST kind and target to restrict shared access permanently. For the uploader's explicit withdrawal of a shared media file, also send withdrawUploadVersion matching its current version. Only the claimant can GET the resulting case by ID. Use account/delete separately. |
| catalog, admin | Public-to-members catalog excludes settings. Approved operator claims are documented in the operation table. Catalog inputs include English and Arabic labels ≤120, kind, optional definition ≤65,536 and published flag. Published templates must use canvas schema 1 and omit private media, source fields, memory IDs and QR references. Published themes need background and text colors and a supported font. Category artwork requires rightsConfirmed and strict static PNG validation. Use an 8-bit static grayscale or RGB PNG, optionally with alpha, up to 1024×1024 with only IHDR, IDAT and IEND chunks. Update with version. Admin account and audit pages have limits of 50 and 100 respectively. |

## Operations and import schema 1

Use a new nonempty UUID for each operation. Replaying the same request returns its receipt. A different payload under the same UUID conflicts. For pre-upgrade book and PDF operations with no request fingerprint, reload current state after a 409 before deciding whether a new operation is needed. Poll the returned ID on the corresponding jobs, bulk-operations or imports resource. For batch outcomes, fetch items in pages of 100 and inspect each outcome independently. A completed job may include conflicts. Generation proposals expire after 24 hours. Accept one choice explicitly with its zero-based index and a new operation UUID. Changes to selected inputs can make a proposal stale.

POST the raw body to `/api/v1/imports?operation=<UUID>&format=json|csv|zip`. Import requires an active space. Upload media through the existing resumable pipeline first for CSV or JSON.

- JSON uses `{"schema":1,"memories":[{"id":"<source UUID>","content":{"title":"Trip","date":"2025-06-01","photos":["<ready shared UUID>"],"categories":["<source UUID>"]}}]}`. The content uses MemoryContent, including primary for multiple photos. Optional categories contain id, name and arabic.
- CSV uses the exact header `id,title,date,photo,category` and one source UUID, title, ISO date, ready photo UUID and source category UUID per record. Quote titles containing commas.
- ZIP reads the exported manifest.json with schema 1, memories/{uuid}.json, optional categories.json and originals/{uuid} referenced by the originals array. Only memory inputs and referenced files are imported. The reader ignores user identities, privileges and unrelated export sections. Limits include 512 MB uploaded, 2,000 entries, 1 GB expanded, 100× per entry, 500 memories and per-format media limits. Raw JSON and CSV are limited to 4 MB.

GET the preview to review groups, issues, suggested mappings and duplicates. PUT mappings with the preview version. POST confirm with the latest version, selected source IDs and corrections, explicit category mappings, reuseDuplicates and a new operation UUID. Poll the returned import ID. Reverse with another operation UUID. Inspect the reversal's own items for conflict or unavailability. The [decision log](../business/Decisions.md) defines retention, withdrawal and reversal behavior.

## Canvas schema 1

Sort by layer ascending with source order breaking ties. Center the whole canvas on the sheet using the smaller width/height scale, clip at the sheet and element boxes, and rotate about each element center. Fit photos and video posters with contain. A4 is 210 × 297 mm, A5 is 148 × 210 mm and square is 210 × 210 mm. Landscape swaps the sides. A printed QR needs at least 25 mm per side, full page containment, no rotation and an unobstructed quiet zone.

The existing icon string carries saved artwork. Shapes, decorations and stickers recognize rectangle, ellipse, triangle, diamond, star and heart. An unspecified shape is a rectangle. With no literal text or icon, a sticker is a star and a decoration is a flourish. Frames are hollow with a 4% inset, rectangular by default and oval for ellipse or round. Other glyphs are escaped literal content. See [the canonical mapping](../../src/OurChapter.Domain/Books/Canvas.cs) and [vector paths](../../src/OurChapter.Infrastructure/Publishing/PrintRenderer.cs). None of these fields load HTML, script or remote assets.

POST books/{id}/layout with operation, version and catalogId. Supply page for a frame, decoration, sticker, background or font. Templates can append or replace a page. A theme applies to the book. The response identifies the saved revision. Reload the saved design for generated element IDs. Retirement prevents new use and preserves copied artwork. Existing schema 1 snapshots require no conversion.

A design has a title, optional language (ar, en or mixed), description, dedication, cover and soundtrack IDs, optional theme and template labels and at most 500 ordered pages. Each page has an ID, integer width and height in 1–10,000 canvas units, optional chapter, background, audio and transition. Each of up to 500 elements has a unique ID, kind, x, y, width, height and layer. Persist dragging and resizing by submitting the new values. Positions range from −10,000 to 10,000. Sizes must be positive and at most 10,000. Rotation is in degrees from −360 to 360. RGB colors use #RRGGBB. Typography uses sans-serif, serif or monospace, sizes 4–512, and start, center or end alignment. Text is limited to 20,000 characters. Each snapshot is capped at 4 million serialized characters.

Kinds include text, photo, video, audio, frame, sticker, decoration, shape, date, qr, placeholder and note. Bind media by shared ID and matching kind. Optional links require HTTPS. Animation names are fade, slide, pulse or zoom. Page transitions are fade, flip, turn or slide. Icons, loop, volume (0–1, default 1) and autoplay persist as metadata. The playback contract requires an initial gesture and exclusive audio. Playback and export status include a localized rights notice. Use only authorized media. External videos require visible, provider-compliant playback. Audio extraction and hidden playback are prohibited. Revocation cannot recall previous downloads or prints. Notes are excluded by default. Only an explicit printFallback can appear in their place. Video uses a preview, and audio a static marker. This is a backend document protocol. No interactive editor or playback client is included.

## Current-user capabilities (`OC-MASTER-014`)

Both routes require a valid authenticated bearer session, respect suspension, erasure, and session revocation, require no Couple Space membership, emit no `admin.attempt.*` audit rows, and return `Cache-Control: private,no-store`.

### `GET /api/v1/me/permissions`

Resolves exclusively from the authenticated request's validated permission claims (`AdminPermissions.ClaimType`), filtered against `AdminPermissions.All`, deduplicated, and returned in canonical order. Does not accept account ID or email query inputs and never exposes unrelated Identity claims, tokens, or stamps.

- SuperAdmin / administrator example:

```json
{
  "isAdmin": true,
  "permissions": ["platform.read", "catalog.manage"]
}
```

- Ordinary user example:

```json
{
  "isAdmin": false,
  "permissions": []
}
```

### `GET /api/v1/me/features`

Evaluates effective runtime availability for `generation`, `import`, and `bulk` through the shared `FeatureAvailability` service used by `Operations.Start`:

- Missing settings default to enabled (`true`).
- Published settings with `enabled: true` keep the feature enabled; published settings with `enabled: false` disable it.
- Unpublished settings are ignored (so unpublishing the only disabled setting returns the feature to enabled by default).
- Unknown setting keys and invalid legacy JSON definitions are ignored.
- When duplicate published settings exist for the same key, any explicit `enabled: false` disables the feature, matching `Operations.Start` enforcement (`409 feature.disabled`). Previously created operations preserve replay idempotency.

Example response:

```json
{
  "generation": false,
  "import": true,
  "bulk": true
}
```

## Other surfaces

GET /health/live reports process availability. GET /health/ready checks SQL connectivity, migrations and a write probe on private storage. SignalR uses /api/v1/live and requires bearer authentication. Invoke Subscribe with a book ID or SubscribeMemory with a memory ID. The invocation returns the number of distinct authorized users present across API instances with live SQL leases. A connection follows one resource at a time. Switching resources emits left on the previous subscription. Reconnect with a fresh bearer token, subscribe again and reload the memory or fetch book revisions after the last seen number. WatchNotifications streams changed unread counts. GET /api/v1/activity returns paged shared change metadata. Events named changed contain resource ID, version and kind. They are hints to fetch committed state. No query-string access tokens are accepted.
