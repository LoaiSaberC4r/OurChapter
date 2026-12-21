# Security and operating limits

## Access

Use HTTPS. Authentication is bearer-only. JWT issuer, audience, lifetime and HS256 signing key are checked before live session and account lookup. Sessions expire absolutely after 24 hours or 30 remembered days by default. Access tokens last ten minutes. Identity checks passwords and TOTP or recovery codes. Password reset keeps two-factor enabled. Changing credentials and requesting account deletion revoke sessions. Session revocation is enforced on new requests. Live book updates recheck each subscriber.

Opaque refresh values and six-digit codes are generated using the platform random generator. Only keyed digests are stored in challenge and refresh records. Challenge validity defaults to ten minutes, five guesses and a sixty-second resend cooldown. New outbound email bodies are protected with a per-recipient and message Data Protection purpose, cleared on delivery and excluded from logs. Use restricted key storage, protect backups, and encrypt keys at rest outside development. Configure secrets through an external secret store. Never share access tokens, OTPs or private media with support.

The API resolves membership from SQL on every authenticated call. Restricted spaces are omitted from the actor. Filters, explicit resource predicates, session checks, optimistic versions, database uniqueness and composite photo constraints work together. Workers that bypass filters must use the job's authoritative user, tenant or source bindings. Aggregate administrative projections bypass filters for counts only. Routine administrators cannot read content through the administrative API. Operators must separate roles from personal memberships.

Input bounds, typed IDs, server-generated file names and SQL parameterization protect persistence. API routes do not serve private directories. External links are HTTPS-only metadata and are never fetched on the server. Media requires a positive clamd response. Failure leaves content unavailable. Use current virus signatures and a locked-down processing environment. STARTTLS is mandatory for delivery. Keep the SMTP host, key store and scanner on trusted networks.

## Recovery safeguards

Set RecoveryHold=true outside the database on both hosts before restoring any backup. The hosts refuse startup while the hold is active. Isolate the restored objects, database and key ring. Reconcile more recent erasure and privacy holds, revoked accounts, sessions, credentials, challenges, pending email, approved deletions and export files against authoritative records. Invalidate pre-restore authentication material and stale jobs. Recheck access with independent test accounts. Lift the hold only after review. There is no independent tombstone ledger or automatic reconciliation of post-backup actions. Do not restore a historical copy directly into serving infrastructure.

## Release gaps

- A legitimate removal request restricts shared access for both partners. Ownership verification, unfreeze, dispute handling and final erasure need approved rules. A malicious request could deny access pending review.
- Web push opt-in stores protected, host-allowlisted subscription details. The VAPID sender uses an HTTPS allowlist and disabled redirects. Production delivery, provider choice and key custody still need validation.
- A single-process IP limiter and in-memory presence registry do not coordinate replicas. Long streams recheck membership, session and file eligibility at most every 256 KiB. Bytes already delivered cannot be recalled. Distributed authority, key rotation, TOTP secret encryption at rest and independent abuse testing need review.
- Decoder resource controls are partial. Production isolation, malformed-media testing, residue cleanup for terminal processing failures, and HEIC/codec portability tests are still required. Chrome sandbox compatibility must be checked in the actual runtime.
- Test QA is representative. Review registration timing, credential-change reauthentication, authorization races, legal retention, secret rotation, data retention, third-party licenses and infrastructure security before release.
