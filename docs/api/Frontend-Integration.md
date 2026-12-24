# Frontend integration guide

Use the [203-operation inventory](Operations.md) to locate each request and response, [OpenAPI](openapi-v1.json) for DTOs and [v1 rules](README.md) for field limits. All paths below are relative to `/api/v1`. The [verification report](../development/OC-MASTER-004.md) records which checks ran. No client is included.

## Request and recovery rules

- Send the latest bearer token in Authorization. Use Accept-Language ar or en. Read account zone and direction from GET locale. Send civil dates as YYYY-MM-DD and instants with an offset. Keep IDs opaque and use the server's versions. A resource ID, QR, notification or search hit is never proof of access.
- Generate a new UUID per logical operation wherever the contract accepts operation. Persist it with the exact payload until the result is known. On a lost response, replay that pair. On 409, reload current state and present changes before submitting a new command. A pre-upgrade revision or PDF receipt without enough evidence for an exact replay can also return operation.conflict.
- Use Problem Details code and errors for field handling and title for localized display. Keep traceId or X-Correlation-ID for support. Never include tokens, codes or private body data in diagnostics. Correct input on 400, check limits on 413, back off on 429 and retry transient 503 reads with a cap. A 403 or 404 can mean access was withdrawn. Remove stale content and stop playback or download.
- For 202 keep the returned ID or Location. Poll with bounded backoff, inspect failure and per-item results, and stop when terminal. Cancellation is a request. Refresh status and retain already committed results. Use the specific retry route where offered. Avoid repeating writes without an operation key after an uncertain outcome.
- Page with the relevant offset, limit, after or before parameter in the inventory. Reset the cursor on filter or membership changes. Expect independently updated pages to change between requests. For protected downloads use GET with an optional Range header. Honor Content-Type, Content-Range, Content-Disposition when supplied, 200 versus 206 and 416. Discard truncated responses after an authorization change. Do not share or persist private response URLs in a public cache.

## Account and couple

1. POST auth/register, confirm the email using auth/verify/confirm, then POST auth/login. Use auth/verify/request for a replacement code. Password reset uses auth/reset/request and auth/reset/confirm. The second factor remains required when enabled.
2. Serialize auth/refresh calls across tabs. Atomically replace both tokens on success. Reuse can invalidate the entire session. A failed refresh requires authentication again. Manage devices through account/sessions, use auth/logout on sign-out and clear private client state. Keep TOTP setup secrets and one-time recovery codes out of telemetry.
3. Load account, locale and catalog. For a new space, upload a staged photo and wait for ready. POST space with its ID and the name. A published category must exist. Invite by email through invitations. The verified matching account accepts the current token through invitations/accept. A resend invalidates the old token. Refresh space and membership after acceptance or conflict. Both members use the same editing contracts.

## Upload and memory

1. POST media/uploads with 1–20 descriptors. Choose shared for a library asset or capsule for a private attachment. Set voice for recordings. Use the declared MIME and exact byte size.
2. PUT raw bytes to media/uploads/{id}?offset={received} with Content-Length. The default maximum chunk is 4,194,304 bytes. After interruption GET the upload state and resume at received. An older chunk can be replayed only with identical length and bytes.
3. Wait for processing. On duplicate, use duplicateOf when authorized. Retry failed processing via POST media/uploads/{id}/retry. DELETE cancels an incomplete upload. Only ready media belongs in a memory. Use preview, playback or original separately for each fetch.
4. GET categories and POST memories with a title, date, at least one category and 1–100 distinct photos. Pick a primary for multiple photos. PUT memories/{id}?version={current} replaces content. Read the saved version. For bulk jobs poll memories/bulk-operations/{id} and fetch items. A successful job can contain individually rejected edits.
5. Use memories with view, filters, sort and paging for the explorer. Search and saved filters return current permitted matches. The automatic book uses books/automatic. Interactions distinguish favorite from shared-favorite. Fetch journey and the requested year review using the account calendar.

## Books, editor and live changes

- POST books for an independent design or books/quick with selected memory IDs. Generation preview estimates choices. POST books/generation/jobs, poll the job and GET its proposals. POST accept with a fresh operation and zero-based index. Regeneration uses books/{id}/regeneration and its proposal-specific accept route. Refresh stale or expired inputs before starting again.
- GET the book and individual pages. Send ordered saves with the head version to PUT canvas or PUT pages under books/{id}. Keep autosaves serialized. On version conflict reload and reconcile local changes. Apply catalog artwork via POST layout. Source refresh requires the memory's sourceVersion. Undo, redo, finalize, reopen and revision restore are versioned operations.
- For a populated book's format change, first POST preview for the proposed sheet and orientation, poll the export until ready and submit its ID as layoutPreview with the unchanged page array. Make separate edits afterward.
- Connect to SignalR at /api/v1/live with a bearer header. Use an authenticated transport that supports headers. Query-string tokens are rejected. Invoke Subscribe(bookId) or SubscribeMemory(memoryId) for the current resource. The result is the distinct presence count. A new subscription replaces the old one. The changed(resourceId, version, kind) event includes joined and left presence hints at version zero. On other hints fetch committed state, deduplicate by version and recover gaps with revisions?after={number} or the current memory. Reauthenticate and resubscribe after reconnect.
- Stream WatchNotifications for the initial unread count and subsequent count changes. Refresh GET notifications for details. POST notifications/{id}/read or notifications/read-all, DELETE notifications/{id} to dismiss and GET notifications/{id}/target before navigating. Manage device subscriptions independently of account channel preferences. Essential account alerts remain enabled.

## Print, QR and capsules

- Use the [canvas protocol](README.md#canvas-schema-1) for geometry and static fallbacks. POST exports with kind pdf, target book UUID, optional revision and print settings. Poll exports/{id}. Download only in ready state using exports/{id}/download. Surface print.resolution, expiry and rights. DELETE revokes. Recheck access before retrying any download.
- POST qr using media for a shared audio, voice or video ID. Other kinds include memory, category, book, gallery and external. GET qr/{id}/image for the PNG. After scanning, authenticate and resolve qr/{id} again. Navigate only when resolution succeeds. Preserve white margins and contrast and avoid covering codes with other layers.
- POST capsules with a partner recipient, both flag, future opening instant and payload. Attach only ready capsule media. Revise the draft with its version and POST seal?version={version} under its ID. After sealing, hide payloads until the server authorizes contents and media/{file}. A partner-only capsule remains closed to its author. Ordinary library and export endpoints never expose enclosed files.

## Portability, privacy and support

- Use personal, world, category, memory or activity exports as appropriate. For imports POST the raw body with operation and format. Review preview, PUT category mappings with the preview version and POST confirm with explicit selections. Follow the returned import ID, inspect items and report, and retry only eligible failures. POST reverse with a new operation. Inspect imports/reversals/{id}/items for later edits that prevent reversal. The [schema](README.md#operations-and-import-schema-1) describes supported sections and limits.
- Check media dependencies before POST deleted. Use the returned deletion record and version for restore, request, approve or reject. Ordinary recovery lasts 30 days. Treat privacy submission and personal withdrawal separately. A restriction can invalidate shared views, streams and queued output immediately. Clear cached state and show a neutral unavailable result. Account deletion signs out the requester.
- Use the minimum grant listed in Operations. Operators can inspect sanitized job status with jobs.manage and request an eligible retry with jobs.retry. Check the existing job before retrying. Search rebuild, storage reconciliation, backups, catalog publication and account administration have independent grants. Never offer impersonation or a private-content browser.

## Client acceptance

The client owns navigation, independent partner journeys, editor gestures, conflict presentation, typography, RTL/LTR layout, accessibility, consent and visible media playback. Require an initial gesture, honor exclusive audio, never extract external sound or hide a video player, and handle missing media explicitly. Verify QR landing, physical scans and editor-to-PDF comparisons separately. Real delivery, content rights, infrastructure, monitoring and production capacity have independent owners.
