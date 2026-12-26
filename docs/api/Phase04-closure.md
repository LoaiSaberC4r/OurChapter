# Phase 04.1 API additions

All operations use the current v1 bearer and no-store response policy. See the generated [operation inventory](Operations.md) for wire types. Never capture bodies, private identifiers or request query values in diagnostics.

| Method and path under /api/v1 | Semantics |
| --- | --- |
| POST memories/explore | Read only. Same Explore handler as the existing GET, including automatic book order. Send private criteria in JSON. |
| POST memories/filters | Creates a transient, immutable Explore reference. No operation key or automatic replay. Absolute lifetime 30 minutes, up to 1024 references per application instance. |
| GET memories/filters/{id} | Same account, space and still-valid originating session. Reauthentication can supply a different valid session. Expiry, restart, eviction and unknown references are unavailable. |
| POST journey/places | Read only. JSON place search. 50 named groups or exact coordinate groups per page. |
| POST journey/pin | Read only. Pass the representative ID, same search and offset. The server resolves the coordinates inside the authorized query. Returns the current total and up to 50 rows ordered by descending civil date then ID. Missing or deleted anchors give an empty result. |
| GET memories/bulk-operations | Pass restore and optional offset. Up to 20 requester-owned IDs, active first, then recent outcomes within seven days. Read status and paginated items separately. Never replay the command for recovery. |
| POST notifications/push/reconcile | Bind a previously opted-in endpoint to the current account session and refresh device keys. No enrolment on a miss. A new device still uses explicit opt-in. DELETE by owned receipt withdraws the device. |

Malformed input is rejected, invalid credentials require login, and missing membership denies space access. A private lookup may give 404. Push configuration can return 503. Concurrent or ambiguous consent can return 409. Push payloads stay generic and encrypted subscription records without a bound session stay silent until reconciled. Existing job receipts, logical operation keys, optimistic versions, delivery expiry and authenticated byte readers retain their existing contracts.
