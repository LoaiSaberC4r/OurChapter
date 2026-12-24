# Security and operating limits

## Access

Use HTTPS. Authentication is bearer-only. JWT issuer, audience, lifetime and HS256 signing key are checked before live session and account lookup. Sessions expire absolutely after 24 hours or 30 remembered days by default. Access tokens last ten minutes. Identity checks passwords and TOTP or recovery codes. ProtectedTokens binds new authenticator secrets and code sets to their account, provider and name through Data Protection. Housekeeping protects legacy rows conditionally. A lost factor requires a session, password and unused recovery code. Password reset keeps two-factor enabled. Changing credentials and requesting account deletion revoke sessions. Session revocation is enforced on new requests. Live book updates recheck each subscriber.

Opaque refresh values and six-digit codes are generated using the platform random generator. Only keyed digests are stored in challenge and refresh records. Challenge validity defaults to ten minutes, five guesses and a sixty-second resend cooldown. New outbound email bodies are protected with a per-recipient and message Data Protection purpose, cleared on delivery and excluded from logs. Use restricted key storage, protect backups, and encrypt keys at rest outside development. Configure secrets through an external secret store. Never share access tokens, OTPs or private media with support.

The API resolves membership from SQL on every authenticated call. Restricted spaces are omitted from the actor. Filters, explicit resource predicates, session checks, optimistic versions, database uniqueness and composite photo constraints work together. Workers that bypass filters must use the job's authoritative user, tenant or source bindings. Aggregate administrative projections bypass filters for counts only. Routine administrators cannot read content through the administrative API. Operators must separate roles from personal memberships.

Input bounds, typed IDs, server-generated file names and SQL parameterization protect persistence. API routes do not serve private directories. External links are HTTPS-only metadata and are never fetched on the server. Media requires a positive clamd response. Failure leaves content unavailable. Use current virus signatures and a locked-down processing environment. STARTTLS is mandatory for delivery. Keep the SMTP host, key store and scanner on trusted networks.

## Recovery safeguards

Set RecoveryHold=true outside the database on both hosts before restoring any backup. The hosts refuse startup while the hold is active. Isolate the restored objects, database and key ring. Reconcile more recent erasure and privacy holds, revoked accounts, sessions, credentials, challenges, pending email, approved deletions and export files against authoritative records. Invalidate pre-restore authentication material and stale jobs. Recheck access with independent test accounts. Lift the hold only after review. There is no independent tombstone ledger or automatic reconciliation of post-backup actions. Do not restore a historical copy directly into serving infrastructure.

## Operational security boundaries

- A privacy claim permanently restricts shared access for both partners. Only the uploader can explicitly withdraw a shared upload. A claim can deny access to the other partner. There is no staff override. See the [decision log](../business/Decisions.md) for the restrictive dispute policy and the [runbook](../development/Runbook.md) for isolated restore checks.
- Web push opt-in stores protected, host-allowlisted subscription details. The VAPID sender uses an HTTPS allowlist and disabled redirects. Production delivery, provider choice and key custody still need validation.
- Rate limiting is local to each API process. SQL-backed presence and revision checks span API instances. Long streams recheck membership, session and file eligibility at most every 256 KiB. Bytes already delivered cannot be recalled. Validate shared key custody, key rotation, aggregate rate limits and abuse controls under the intended deployment topology.
- The worker limits upload sizes, ffprobe execution and job duration. Decoder processes inherit the host resource and isolation policy. Keep terminal failures private for authorized retry. Verify the runtime's CPU, memory and sandbox limits, installed codecs and cleanup policy on deployment.
- Test QA is representative. Review registration timing, credential-change reauthentication, authorization races, legal retention, secret rotation, data retention, third-party licenses and infrastructure security before release.

## Worker and transfer boundaries

The request host reads an upload chunk before taking SQL locks. It revalidates the session and current space, ownership, upload state, offset and chunk hash before committing the chunk. The response stream rechecks the session, membership and resource every 256 KiB. A restriction terminates the response at the next boundary. The client may already have received earlier data.

Media and export jobs use random temporary names under the private root. Decoding, scanning, archive assembly and rendering run outside the final serializable transaction. The worker checks the lease, account, space and current asset or publication state before saving. Exports also check the original session and target. The worker moves staged files into place while SQL changes are uncommitted. A rejected job discards staging files. A partial move triggers cleanup, with retry inputs retained. Downloads always require a committed ready record.

SQL and local storage have no shared atomic commit. A crash or an ambiguous commit after a rename may leave an inaccessible file for reconciliation. Never automatically delete durable originals based on a storage listing alone. Expired jobs can be reclaimed and rerendered. External push providers can accept a message and lose the response, so delivery is not guaranteed exactly once. Each device has a separate retry job, and consent is checked at delivery.
