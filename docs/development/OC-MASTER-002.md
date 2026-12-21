# OC-MASTER-002 acceptance report

**Overall status remains Partial.** This change continues [PR 1](https://github.com/LoaiSaberC4r/OurChapter/pull/1) on codex/oc-master-001-backend. The starting commit 38757c5 matched the remote and its [workflow](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/50830504409) succeeded. The baseline was reproduced locally with 47 product and 323 standalone tests. There were five product projects, four test projects, 8 migrations, 96 REST operations and 81 paths.

## Evidence and decisions

[Requirement traceability](Requirement-Traceability.md) covers 177 requirements, 195 rules and 15 quality requirements. For the 177 business rows, 43 have direct verification, 39 are implemented with further checks needed, 89 remain partial and 6 depend on unresolved policy or operations. No entire module has been signed off. [Business decisions](../business/Decisions.md) identifies all eleven source copies and the approved BR-01 through BR-15. Original planning files were located outside the repository. The task attachment contained the implementation instructions.

[ADR 002](../adr/002-Command-and-query-boundaries.md) records the Wasla comparison, command transaction owner, read-only journey contract, direct handler boundaries, retained EF coupling and standalone library decision. [Security](../architecture/Security.md) covers session revalidation, authorization, administrative access, secrets and release gates. Streams recheck at 256 KiB boundaries. A hold blocks shared access. Account and full-space deletion requests preserve partner data pending review.

## Module report

The previous status was Partial across the business modules. Every test column names source files or test classes in the product suite, except the supplemental Python PDF inspection. See the individual requirements for narrower verified behavior.

| Module | Previous status | Completed work and evidence | Tests | Final status | Blockers or remaining checks |
|---|---|---|---|---|---|
| M01 Accounts | Partial | Serializable credential writes, TOTP disable and recovery-code lifecycle. SQL HTTP tests cover expiry, replacement, bad codes, cooldown, refresh reuse, suspension and password races | Flows, AccountFlow, MembershipFlow | Partial | Lost-factor recovery policy and independent timing review |
| M02 Couple space | Partial | Serializable create, respond and cancel recheck membership. One create and one accept win in races. Replacement invalidates old invitation. Tests also cover pending authoring, cancellation, rejection and independent deletion after joining | LibraryFlow, RulesTests, MembershipFlow, LibraryTests | Partial | Cancellation versus acceptance, erasure race and full-space consent stress |
| M03 Personalization | Partial | Optional start, milestones, color and nullable duration. Partner write conflict returns 409. UTC and Riyadh catch-up tests run across a leap-day boundary | LibraryFlow, Benchmark, MembershipFlow | Partial | Older missed schedules and broader time-zone coverage |
| M04 Categories | Partial | Independent settings, reset, representative fallback, alternative assignment and restore. Assignment versus deletion exercised | CategoryFlow, DependencyFlow | Partial | Legacy default provenance, catalog artwork validation, large reassignment batches |
| M05 Memories | Partial | 100-photo limit, persisted position and actor metadata. Tests exercise primary replacement, invalid edits and canonical reads | MemoryLimits, LibraryFlow, CategoryFlow | Partial | More combinations of edits versus delete and privacy holds |
| M06 Media | Partial | All 15 sample types, original comparison, playback ranges, cancellation, duplicate reuse and reconciliation check. Two simultaneous completion requests share a single processing job | FormatFlow, DependencyFlow, Experiments | Partial | Long recordings, corrupt input matrix, concurrent duplicate uploads, storage interruption and large video capacity |
| M07 Explorer | Partial | Creator, sort, favorites and hidden category handling. SQL plan captured for paged gallery | CategoryFlow, Benchmark | Partial | Combinations of filters and very large libraries |
| M08 Books | Partial | Copied fields and selected source refresh, reopen, restore, selected earlier PDF and independent snapshots exercised. Book records include language metadata and activity times | StudioWorkflow, CanvasTests | Partial | Refresh during a simultaneous source edit and history retention |
| M09 Studio | Partial | Rendered page and size preview, style metadata, author-aware undo and redo and 500-page serialization and render | CanvasTests, StudioWorkflow, Benchmark | Partial | Multi-step redo, full template fidelity and true incremental storage for page reads |
| M10 Multimedia | Partial | Playback policy endpoint, flip transition, thumbnails, playback derivatives and print fallbacks | CanvasTests, FormatFlow, StudioWorkflow | Partial | Player enforcement, browser matrix and broader static element comparison |
| M11 Collaboration | Partial | Memory subscription checks, shared audit feed and author conflicts. Book and memory handshake tests across tenants | LibraryFlow, DependencyFlow, StudioWorkflow | Partial | Reconnect and invalidation under every revocation race, multi-host presence and durable live event replay |
| M12 PDF | Partial | Selected prior revision, page numbers, size preview, link, image and font inspection, QR decode, text-only 500-page PDF Full-size JPEG derivatives are generated for new HEIC uploads | StudioWorkflow, Experiments, Benchmark, scripts/inspect-print.py | Partial | Physical proof, visual shaping comparison, image-heavy capacity and font rights |
| M13 QR | Partial | QR styling and gallery, category and external targets. Cross-space and deleted target denial and raster scan | LibraryFlow, StudioWorkflow, DependencyFlow | Partial | Printed scan, caption fidelity and historical destination policy |
| M14 Rediscovery | Partial | Prior-year date match, milestones and location filters with local clock. Daily reminders include yesterday. A paged retrospective groups existing memories by month A fixed clock exercises February 29 and missed local midnight across two zones | CategoryFlow, Benchmark, MembershipFlow | Partial | Broader time-zone coverage, discovery notification navigation and missed periods beyond one day |
| M15 Capsules | Partial | Both mode, editable draft, optional image, immutable seal, time boundary and two opening notices | CapsuleTests, StudioWorkflow, LibraryFlow | Partial | Restart with sealed attachments and privacy removal during opening |
| M16 Statistics | Partial | Null duration, special dates and reused-photo counts. 1,000 memories share one photo and ten locations | Benchmark, MembershipFlow | Partial | Time-zone clock boundaries and empty and restricted datasets |
| M17 Notifications | Partial | VAPID encryption, consent, expiry, inbox controls, notification job fan-out, aggregation and bilingual alerts. Controlled HTTP provider and local outbox exercised SQL-backed delivery tested through the worker with a device registered twice and then removed | PushTests, DependencyFlow, StudioWorkflow, EmailOutboxTests, PushFlow | Partial | Real provider registration, browser receipt, retries after partial delivery and high-contention aggregation |
| M18 Recovery | Partial | Joint approval, rejection, category reassignment and revision restore. Removed book photos use placeholders and categories use fallback | RecoveryTests, DependencyFlow, CategoryFlow, StudioWorkflow | Partial | Scheduled purge races and policy for disputed content |
| M19 Privacy | Partial | Transfer authorization boundaries, independent account hold and shared deletion approval. Cross-space and restricted access checks. Tests cover approval holds and independent account erasure requests preserving partner data Queued purge and export are held after a restriction | PolicyTests, LibraryFlow, AccountFlow, MembershipFlow | Partial | Ownership, final erasure, remaining partner access, encrypted operations, automatic backups and restore reconciliation |
| M20 Administration | Partial | Separate permission checks, couple metadata, settings, health, audit and topic-only support. Catalog operators cannot edit settings | PolicyTests, LibraryFlow | Partial | Production role provisioning, escalation and complete permission-by-operation testing |
| M21 Portability | Partial | Personal, memory, category, world and historical PDF exercised. Manifest includes media attributes and deduplicated originals | DependencyFlow, LibraryFlow, StudioWorkflow | Partial | Archive completeness review and privacy changes mid-generation |
| M22 Localization | Partial | Bilingual business errors and validation fields, locale and direction metadata. Mixed PDF text and localized fields exercised | PolicyTests, Experiments, StudioWorkflow, MembershipFlow | Partial | Full localized validation coverage, template and visual RTL audit |

## Validation

- .NET 10.0.302 restore and Release build completed with no warnings or errors. The full local run enabled SQL, browser, media fixtures, scanner, performance and Compose tests. 68 passed, zero failed and zero skipped across Domain 16, Application 8, Architecture 9 and Integration 35. Earlier runs exposed conflict response handling and a plan-capture test defect. Both were corrected and rerun.
- Standalone BuildingBlock Release build passed with 323 tests, zero failed and zero skipped. The nine-project NuGet vulnerability check included transitive dependencies and reported no known vulnerable packages from configured sources. A local secret-pattern scan found no matches in the 115 changed files. The staged diff passed Git whitespace checks. The scan does not detect all credential forms.
- [Migration inventory](../database/Schema.md) now includes fourteen migrations. The first eight are unchanged. A clean SQL Server 2022 Testcontainer install and an upgrade from PushConsent preserved the seeded name, leap-day start and version. EF reported no pending changes. The suite exercised FK enforcement, rollback, optimistic concurrency and job lease recovery.
- [OpenAPI](../api/openapi-v1.json) and the [operation table](../api/Operations.md) were regenerated from the running test host. 122 REST operations on 103 paths. New routes include source comparison, revision restore, preview, upload recovery, media dependencies, unread and activity queries, support and operational health.
- API, worker and scanner images built with Docker Compose. Automatic review rejected a combined startup, migration and cleanup command. The substitute Compose smoke check starts temporary API and worker containers against a fresh database on the SQL Testcontainer, probes live, ready and OpenAPI and stops those containers. No full four-service soak or production migration was performed.
- Development provider checks used protected local outbox messages, synthetic fixtures, an intercepted VAPID request, a local scanner and a sandboxed browser. No external mail or live browser push was sent. No cloud environment was provisioned.

## Performance and rendering

Windows 10 build 19045, 16 logical processors, .NET Release TestServer, SQL Server 2022 in Docker Desktop, native FFmpeg 9, ClamAV and Edge. See [runbook](Runbook.md) for opt-ins. One synthetic tenant had 1,000 dated memories, ten locations, one reused photo and a 500-page text book. After one warm-up per route, each serial route received twenty requests. The mixed sample ran ten waves of five simultaneous reads. P95 uses the nearest rank over completed request durations including response buffering. No WAN, TLS termination or competing production tenants were simulated.

| Operation | Samples | P95 ms | Maximum ms |
|---|---:|---:|---:|
| Login | 20 | 164.3 | 184.2 |
| Gallery at offset 300 | 20 | 11.8 | 12.2 |
| Category | 20 | 16.0 | 21.5 |
| Media | 20 | 11.4 | 11.7 |
| Last book page | 20 | 58.2 | 58.5 |
| Statistics | 20 | 26.3 | 30.5 |
| Five parallel reads | 50 | 60.8 | 65.5 |

The gallery plan initially scanned the clustered key and sorted. A covering index changed the measured SQL plan to a seek on IX_Memories_SpaceId_Deleted_Date_Id with no separate sort. The plan query uses the gallery projection and offset, with a single tenant. The page retrieval path still deserializes the saved design. The media query uses a small library. These measurements apply only to this workload.

The measured queue drain including a 500-page text PDF took 3,660 ms. The two smaller publications together took 4,136 ms including queue overhead. The test process peak working set was 422,752,256 bytes, excluding the database and external browser processes. A single upload per format took 346–476 ms for images, 453–509 ms for video, 424–517 ms for audio and 38–75 ms for attachments including queue drain. Original bytes were compared after download. Tests used generated 64×64 still images, single-frame videos, 0.4-second audio, a one-page PDF, DOCX and text. These are format probes, with no maximum-size or codec coverage claim.

The PDF check parsed page counts, A5 landscape and square dimensions, embedded font data, images and hyperlink annotations. The printable QR decoded to the expected private URL after rasterizing at 240 DPI. The browser experiment checked mixed-direction text and rotation. The high-quality path requests full originals or a full-size HEIC derivative and flags insufficient resolution against 300 DPI. Physical scanability, printed color, visual shaping, cross-platform codecs and license clearance require separate evidence.

## Acceptance checklist

- [x] Review business sources, architecture, all module areas and approved decisions.
- [x] Preserve the existing architecture and migration history. Add regression tests and verify local installation and upgrade.
- [x] Exercise media formats, book revision and collaboration paths, generated PDF artifacts, controlled Web Push and both capsule recipient modes.
- [x] Measure a declared local workload. Update generated contracts, progress, and individual requirement status.
- [x] Keep frontend, deployment and merge outside this change.
- [ ] Close remaining partial rows, including verification of security races, storage failure and large-file recovery, authorization during rendering, multi-client reconnection and complete bilingual behavior.
- [ ] Resolve ownership, remaining-partner disclosure, retention, final erasure, exceptional access and backup recovery. Confirm production providers, operations, rights and licensing.

## Next acceptance work

Start with a deterministic job barrier around media processing, export publication and purge. Trigger privacy restriction or session revocation from a second SQL scope while paused, then resume. Assert that no artifact can be fetched or restored, that held content remains recoverable under review and that retry after restart does not double-deliver a notice. Repeat with the losing invitation and account erasure requests. The traceability table identifies the other outstanding checks.
