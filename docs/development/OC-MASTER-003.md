# OC-MASTER-003 backend implementation and verification

## Repository

- The branch `codex/oc-master-003-advanced-backend` starts at `ae395fc1bfe05d234dba318cac5cb55221b062c4` on master.
- Backend commits are `d15404a`, `7463f63` and `3cbc973434e379dfc224c78358886273ac1b47bc`. The final implementation and test commit is `c92b7cf1baaf6467c3bea559542c91702a057580`. The documentation commit containing this report is identifiable with `git log -1 --format=%H -- docs/development/OC-MASTER-003.md`.
- No PR, merge, production migration, deployment, real user mail or frontend changes.

## Implementation and feature matrix

The domain keeps the transition and version rules. Application commands share operation receipts and per-item outcomes. Infrastructure implements SQL queries, file processing, protected storage and recovery. The API and worker share access checks. The worker renews leases in independent scopes, journals files before promotion and rejects stale completions. Failures have bounded retries and sanitized status. [HTTP operations](../api/Operations.md) use the /api/v1 prefix. [Schema](../database/Schema.md) and [traceability](Requirement-Traceability.md) give the corresponding module details for M01–M22.

| RequirementId | ImplementationLocation | Persistence | APIOrWorkerEntryPoint | Authorization | ValidationEvidence | Status |
|---|---|---|---|---|---|---|
| F01 Advanced memories | Library/Bulk, TagManager, MediaInsights, BatchJob | Operations, items, tags, memory links | memories/bulk-operations, duplicate, tags, quality | Current space, requester and item versions | AdvancedFlow mixed results, replay, tag rename, duplicate suggestions and outsider denial | Verified |
| F02 Search | Library/Search, Persistence/Search and SearchMaintenance | Persisted SQL search keys, live book JSON, saved filters | search, search/saved, admin/search/rebuild | Current visible resources, private filters, search.manage for maintenance | AdvancedFlow isolation and rebuild, ExplorerFlow, SQL workload | Verified |
| F03 Media | Inspection, Processor, MediaInsights, Derivatives | Assets, parts, digests, metadata and preview keys | media, grouping/preview, media and derivative jobs | Owner or eligible member, current source and job lease | FormatFlow 15 formats, byte comparisons and ranges, AdvancedFlow derivative replacement, WorkerRaces | Verified |
| F04 Book generation | Books/Generation, Composer, GenerationJob | Versioned source selection, proposals, books and revisions | books/generation/preview, jobs, accept, regeneration | Requester, current source versions and eligible media | AdvancedFlow replay and stale denial, Benchmark, StudioWorkflow | Verified |
| F05 History | SharedActivity, Books/Compare, ExportJob | Structured audit and revision snapshots | activities, activities/export, versions/compare | Live target visibility, personal activity limited to actor | DependencyFlow metadata export, StudioWorkflow revision comparison, NoticeFlow aggregation | Verified |
| F06 Storage | StorageMaintenance, Reconcile, StagedJob | Artifact journal, usage history and orphan observations | storage/usage, storage/history, admin/storage/reconciliation | Space usage, storage.manage, fenced workers | AdvancedFlow checksum and usage, ProcessRecovery, WorkerRaces | Verified |
| F07 Recovery | Governance/Backups, SqlRecovery, ProtectedSet | Job history, independent key ring, authenticated manifest and files | admin/backups, verify, scheduled backup and retirement | backup.manage or configured schedule, isolated restore only | AdvancedFlow SQL backup, full and point-in-time verification, restricted copy and cleanup | Verified |
| F08 Administration | OperationsAdmin, Administration, CatalogArtwork | Identity grants, catalog, settings, tickets and audit | admin/jobs, settings, catalog, permissions, support | Named permission per operation, metadata only | AdminFlow, privilege boundaries and denied job retries | Verified |
| F09 Import | Imports, ImportReader, BatchJob | Staged chunks, mappings, operation and item results | imports, preview, confirm, reverse | Requester and space, explicit selection, unchanged imports only | AdvancedFlow traversal rejection, replay, conflict, ZIP round trip through scan and derivatives | Verified |
| F10 Security | Accounts, ProtectedTokens, DeploymentSecurity, BookHub, Erasure | Identity, session and refresh state, presence, restrictions and tombstones | account/security, sessions, live, privacy and cleanup jobs | Live account, session, membership and resource, additional proof for recovery | AccountFlow, DownloadRaces, RealtimeFlow, MembershipFlow and encryption checks | Verified |

Verification here means exercised integrated backend paths in the test environment. It does not infer coverage of every provider, failure combination or client interaction. [Decisions D16–D27](../business/Decisions.md) resolve the delegated policies. Account erasure restricts the space and preserves the other member's records. A dispute freezes access. Only an uploader can explicitly withdraw their upload. Two distinct approvals and 30 days are required for shared erasure. Staff have no private-content override. No outstanding business decision is required for these flows.

## Existing requirements and acceptance

| Scope | Baseline | After change |
|---|---|---|
| 177 business requirements | 79 verified, 34 implemented, 58 partial, 6 blocked | 167 verified, 10 implemented with narrower direct evidence |
| 15 quality requirements | 1 verified, 13 partial, 1 deferred | 12 verified, 2 implemented with narrower direct evidence, 1 deferred |

No known missing, partial, incorrect, unimplemented or policy-blocked entries remain in the backend matrix. The separate [requirement table](Requirement-Traceability.md) distinguishes implementation from direct verification. The following rows retain narrower evidence.

- REQ-M12-005 has snapshot, revision, multimedia and PDF coverage. Pixel equivalence for every editor operation and composition was not evaluated.
- REQ-M10-009, M19-008 and M20-004 rely on the catalog, rights declarations, provider restrictions and authorized access. These do not establish licensing for particular content.
- REQ-M13-001, M15-002 and M17-001/002 have representative QR, capsule, inbox, opt-in, retry and provider tests. Physical scans, live provider delivery and every target and recipient combination were not exercised.
- REQ-M22-001/002 cover backend localization and direction. NFR-11 and NFR-14 have architecture, telemetry and health evidence. A replacement storage provider, deployed monitoring and rendered browser screens were not evaluated.

NFR-12 is client-only and excluded. Other exclusions include native applications, public and social features, messaging, relationship changes, subcategories, standalone editors, advanced animation timelines, facial recognition, commerce, licensed music, physical fulfillment, marketing, generative AI, new external provider integrations and production deployment.

## Verification

- Windows, .NET SDK 10.0.302, OurChapter.sln. Restore and Release build succeeded with zero warnings or errors. EF reported no pending model changes. NuGet reported no known vulnerable packages from configured feeds, including transitive dependencies. The Release suite ran 125 tests across domain (16), application (8), architecture (9) and integration (92). No failures or skips. Two existing scenarios were then extended and passed for asset recovery, activity export, editing, version comparison and reversal conflicts. After adding the rights notice, restore and build passed again. Five affected tests passed covering startup, both validation languages, multimedia and the library workflow.
- SQL Server 2022 used disposable databases. Clean creation and upgrade from a populated PushConsent database passed. The 15 existing migrations are unchanged. Six new ones cover worker state, library, presence, storage, import, recovery and search. The first idempotent SQL rehearsal exposed early compilation of a backfill. After deferring it, the reviewed script ran twice on a fresh database with 21 migrations and no DBCC CHECKCONSTRAINTS violations.
- An isolated SQL Server reported encrypted transport and AES-256 TDE state 3. A separate offline container used the Release PrivateStorage provider to write a synthetic original and part on gocryptfs. The underlying files contained no original JPEG and used encrypted names. Both read back byte-for-byte after remount. These are local checks. Destination certificates, storage encryption and key escrow require independent verification.
- Docker Compose configuration and API, worker and scanner builds succeeded. Both hosts started against disposable SQL. The worker rejected an insecure production configuration. A worker killed after journaling staging output recovered to one published export. Two API instances observed committed changes and stopped delivery after revocation.
- COPY_ONLY backup, protected archive, RESTORE VERIFYONLY, isolated full recovery, CHECKDB, inventory reconciliation, post-recovery restrictions and SQL STOPAT passed. Point-in-time verification requires FULL recovery, coverage by the active log and matching object inventory. Gaps or unrelated object changes prevent success. The service does not ingest archived intermediate logs or expose a production restore endpoint.
- The startup document matched the [checked-in OpenAPI](../api/openapi-v1.json) byte-for-byte. Its 203 operations include all 123 baseline operations and 80 additions. All 115 distinct local schema references resolve.
- Edge and FFmpeg ran with synthetic data and ClamAV. Structured inspection of a rendered A5 landscape sample checked dimensions, embedded fonts, mixed Arabic and English, images, clickable link and decoded dynamic QR. A raster inspection checked shaping. No printer, SMTP relay or real push destination was used.

## Performance

The local Windows host had 16 logical processors and 16 GiB RAM. Requests used the in-process API, disposable Docker SQL Server 2022, 1,000 memories, ten locations, one reused photo and a 500-page book. After warm-up the test measured 20 requests per route and ten groups of five concurrent reads. The regular-request reference is 500 ms at P95.

| Request | P95 ms |
|---|---:|
| Login | 167.3 |
| Gallery and category | 10.4 each |
| Media | 12.3 |
| Last book page | 27.4 |
| Journey statistics | 27.7 |
| Arabic search | 213.7 |
| Activities | 11.1 |
| Five concurrent reads, 50 samples | 38.8 |

An earlier Arabic search run reached 2,502 ms at P95. Persisting normalized memory and category fields removed repeated normalization from the scan. SQL full-text was unavailable. Current authorization still applies to every result.

The worker composed 100 photo-first memories in 1.39 s. Queue drain for a 500-page text PDF took 10.67 s. A separate synthetic album used 12 distinct JPEGs totaling 34.55 MB, largest 15.16 MB. Chunked upload, scanning and derivatives took 27.90 s. Composition and acceptance of 24 memories took 346 ms. High-quality export, download and inspection took 19.16 s for a 69.24 MB PDF with images on all 25 pages. Peak test process working set was 1.31 GB including the buffered test download, excluding browser and database processes. A 1,432-byte archive took 231 ms to export and 1.88 s from preview through import. These are local observations. Maximum-size all-photo books and large archive throughput were not measured.

## Remaining decisions and status

All twelve policy decisions have restrictive implementations. The [runbook](Runbook.md) separates production release checks for key custody, encrypted volumes, provider configuration, licensed assets, capacity and recovery objectives. The isolated restore is never a publication mechanism.

**Backend implementation delivered.** The matrix records the evidence for all ten groups. Ten business rows and two quality rows have narrower verification as listed above. No claim of exhaustive acceptance or production readiness is made.
