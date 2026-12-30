# OurChapter implementation progress

## OC-MASTER-012 · Full Database Initialization, Automatic Seeding & Initial SuperAdmin Bootstrap

- Branch `feature/oc-master-012-full-database-seeding` implements independent startup migration and automatic database seeding orchestration in `OurChapter.Infrastructure` (`DatabaseInitializationHostedService`, `DatabaseInitializationLock`, `DatabaseSeeder`, and six modular seeders) controlled through `appsettings.json` (`DatabaseInitialization` and `InitialAdmin`).
- Adds forward migration `20261230173410_DatabaseSeedingTracking` creating `[system].[DatabaseSeeds]` for durable bootstrap identity and idempotent catalog reconciliation without adding metadata columns to business tables.
- Provisions 1 dedicated initial SuperAdmin with all 14 permissions from the single authoritative `AdminPermissions.All` catalog (protecting existing ordinary accounts from accidental elevation) and 48 validated catalog entries: 20 bilingual default categories with 20 original embedded static PNG illustrations (`CatalogArtwork.Verify` verified, resolving `503 catalog.unavailable` on `POST /api/v1/space`), 16 Memory Book Studio starter items aligned 1:1 with `scripts/studio-catalog.sql`, 3 supported fonts (`sans-serif`, `serif`, `monospace`), 6 Couple Space themes, and 3 platform feature switches (`generation`, `import`, `bulk`, enabled by default matching existing absent behavior).
- Enforces cross-process concurrency safety via SQL Server `sp_getapplock` (including `master` creation locking when a target database does not yet exist) and transactional per-group seeding with zero-write no-op restarts.
- Verified Release build (`0` warnings/errors), Release publish, zero pending EF Core model changes, Domain (`21/21`), Application (`8/8`), Architecture (`9/9`), and all 7 essential SQL Server integration test scenarios (`ET-01` through `ET-07`, 10/10 cases including the 4-way configuration matrix) plus published-output initialization verification.

## OC-MASTER-008 · Phase 05 draft

The [backend rehearsal and measurements](OC-MASTER-008.md) cover V2 scenes, generation, shelf and reading projections, private QR and print flows, plus the two migrations. This work remains open for page-level storage, recovery, collaboration, rendering and host verification.

## OC-MASTER-007 · Phase 04.1

The coordinated client uses [seven new operations](../api/Phase04-closure.md) for 216 total. No schema migration. Existing push records require a successful owner reconciliation before delivery. Logout also retires the account's transient filter references. Workspace checks still revalidate every four seconds. The embedded worker gives short notification work a separate scope while the heavy lane is occupied.

High-quality printing still selects originals or the HEIC print derivative. A sandboxed offline Chromium context receives only the resolved private files and produces a stream per pixel-bounded batch. The spool uses a unique private temporary file with delete-on-close. PdfPig copies each page with annotations into the existing staged output. Quota checks, lease renewal, bounded retries, authorization at completion and atomic publication still apply. Check the [host runbook](../deployment/monsterasp-premium-single.md) and the coordinated frontend verification reports before deployment.

## OC-MASTER-004

The [candidate report](OC-MASTER-004.md) supersedes previous verification totals. See the [requirement matrix](Requirement-Traceability.md), [release commands](Runbook.md#full-backend-verification) and [client integration guide](../api/Frontend-Integration.md). The candidate preserves the 203 business operations and adds two forward migrations. It changes journal recovery tests, rendering and catalog snapshots, search projections, tag and batch writes, archive processing, privacy revocation and verification dependencies.

Windows and [hosted Ubuntu](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51590941081) each passed all 136 cases with no skips. Both platforms also passed repeated crash recovery. The verified candidate is d86d6e5. UI/UX and frontend work require owner approval. No production migration, release or change to external planning files was performed.

## OC-MASTER-003

See the [implementation and verification report](OC-MASTER-003.md), [requirement traceability](Requirement-Traceability.md), [decision log](../business/Decisions.md) and [runbook](Runbook.md). This release extends the existing API and worker on the merged master baseline. D16–D27 supersede the previous open policy questions. The records below describe earlier revisions.

## OC-MASTER-002

Continue on [PR 1](https://github.com/LoaiSaberC4r/OurChapter/pull/1) from 38757c5. See the [module report, measurements and acceptance checklist](OC-MASTER-002.md), [requirement traceability](Requirement-Traceability.md) and [command and query ADR](../adr/002-Command-and-query-boundaries.md). The previous report below is retained for historical comparison. Its missing-source assumptions, limits and verification figures have been superseded.

The follow-up after 50f3582 adds SQL-backed race tests, staged worker outputs, repeatable book undo and redo, a required preview for page-size changes, live reconnect tests, authorized notification destinations and coverage of admin writes. The [acceptance report](OC-MASTER-002.md) records test counts, verified requirements and remaining work. Member erasure and full-space requests continue to hold content for policy review.

## OC-MASTER-001 historical implementation and acceptance report

Overall status **In Progress**. This is a development backend with verified representative workflows. Full product acceptance and production readiness remain open.

## Repository and architecture

The clean starting point was 42b42fb on master, with 283 tracked files. There were 218 files under the reusable BuildingBlock tree. Product Domain was an assembly marker. The product depended on template projects, used separate SQL persistence, and contained a single outbox migration. There was no product worker, user domain or business API. No uncommitted work needed merging.

Branch codex/oc-master-001-backend preserves OurChapter.sln, the initial email schema, the CORS policy and the dispatcher’s retry and lease behavior. The product solution contains five projects under src and four under tests. The reusable library has an independent solution at src/BuildingBlock/BuildingBlock.sln. Its SMTP adapter imports MailKit extensions for v5. Standalone tests now locate the repository through Directory.Build.props, and the SDK assertion matches the repository's existing latestFeature setting. Missing public API baseline signatures were recovered from the corresponding Wasla library, excluding its extra problem-result interface. The reference checkout at 612f924 informed JWT policy, single-use challenge lifecycle, protected message delivery and SQL lease patterns. No healthcare business types or credentials were imported.

See the [system design](../architecture/System.md), [ADR](../adr/001-Backend.md), [security review](../architecture/Security.md), [database](../database/Schema.md), [REST inventory](../api/Operations.md), [development instructions](Runbook.md) and [file inventory](Changed-Files.md). The [requirements register](../business/Decisions.md) distinguishes decisions still needed from the pasted master specification.

## Phase log

| Phase | Status | Evidence and next action |
|---|---|---|
| Inspection and architecture | Implemented | Local repositories, histories, build files, template, source, project graphs, outbox, tests, SDK, Docker, SQL Server, FFmpeg and available project materials inspected. Recover the missing numbered documents. |
| 01 Foundation | Verified | Initial Release build and 17 tests passed. Architecture tests enforce direct dependencies. Hosts run, OpenAPI is generated and SQL migrations are explicit. |
| 02 Accounts | In Progress | First 20-test run verified JWT sign-in, single-use verification, concurrent refresh and reset revocation. Expand TOTP, credential-change, abuse and SMTP tests. |
| 03 Couple | In Progress | Cover and defaults are mandatory. The SQL workflow verifies one winning invitation response and rejects a different email. Confirm category catalog and personalization limits. |
| 04 Media | In Progress | Resumed PNG, scan, dimensions and preview exercised with real dependencies. Expand format, codec, resource and hostile-file tests. |
| 05 Memories | In Progress | Unit rules and scoped API workflow passed. Test more edit races, search shapes and SQL join maintenance. |
| 06–07 Books and studio | In Progress | Serialization, concurrency, automatic and snapshot models, 500 simple pages and author-aware undo checks implemented. Verify large renders and all template transitions. |
| 08 Collaboration | In Progress | Comments, replies, favorites, live invalidation and subscription policy implemented. Verify authenticated reconnect, presence and revoked live clients end to end. |
| 09 Publishing | In Progress | Native end-to-end PDF and archive download passed. Container browser probe passed. Review font rights, image resolution and print fidelity. |
| 10 Supporting features | In Progress | Time controls, date discovery, stats, inbox, worker notices and push consent implemented. Complete push delivery and aggregation. |
| 11 Governance | In Progress | Soft deletion, two-party review, dependency gates, space restrictions, operator claims and private archives implemented. Complete reviewed erasure handling after policy decisions. |
| Validation and documentation | In Progress | Evidence below. No production deployment or performance sign-off. |

## Requirements traceability

Module paths refer to files under the named layer or its feature directory. Tests are in tests/OurChapter.*. PrivateLibraryWorkflow uses two spaces and three authenticated accounts.

| # | Module | Implementation | Evidence or remaining work |
|---|---|---|---|
| 1 | Identity and accounts | Infrastructure/Accounts, Security, API/AccountRoutes | Flows, ValidationTests. TOTP setup, recovery and mailbox changes need more coverage. |
| 2 | Couple and invitations | Domain/Couples, Application/Library/Couples | LibraryTests and concurrent acceptance in PrivateLibraryWorkflow. |
| 3 | Personalization | Space.Edit, Journey, Media/Housekeeping | Cover creation tested. Test reminders across time zones and missed schedules. |
| 4 | Categories | Application/Library/Memories, CatalogItem | Administrator claim, catalog bootstrap, required association and duplicate tests. Final default labels unavailable. |
| 5 | Memories | Domain/Memories, Application/Library/Memories | Required fields, primary photo, distinct associations, creation, restore, cross-tenant SQL update denial. |
| 6 | Media library | Domain/Media, Application/Library/Assets, Infrastructure/Media | Duplicate chunk, actual scan, derivative, denied cross-space read. No complete transcoding pipeline or abandoned-upload sweeper. |
| 7 | Explorer | Explore, Memories.Handle | Live filtering and paging for four views. Query plans and large datasets unmeasured. |
| 8 | Books | Domain/Books/Book, Application/Books/Studio | Quick import, duplicate operation, concurrent edit/finalize. Automatic books are live paged projections. |
| 9 | Studio | Canvas, Studio, Layouts | CanvasTests, mixed text and transforms. No separate rendered thumbnail endpoint for pages. Page preview returns a document. |
| 10 | Interactive media | Canvas.Element, PrintRenderer | Metadata supports audio, video, notes, playback and transitions. Static print output is partial. No frontend player. |
| 11 | Collaboration | Interactions, BookHub, LiveChanges | Reply and personal favorite isolation, anonymous negotiation denial, a live cross-tenant subscription denial and a successful member subscription. Delivery is advisory and scoped to book subscriptions. |
| 12 | PDF | Publication, ExportJob, PrintRenderer | Real browser and download exercise. Visual print comparison and font clearance blocked. |
| 13 | Dynamic QR | QrReference, Publishing, Encoder | Private resolution denial and PNG exercised. Customize scale only. |
| 14 | Smart memories | Journey.Discover | Calendar, year and location projections. Validate business semantics against missing documents. |
| 15 | Time capsule | Capsule, Capsules, Notify | CapsuleTests and HTTP pre-open denial. One authorized recipient per draft. No sealed cancellation. |
| 16 | Statistics | Journey.Stats | Definitions in system design. No performance claim. |
| 17 | Notifications | Interactions.Inbox, Notify, Push, protected email outbox | In-app notice, retry and delivery tests. Push opt-in is stored. Push sending and digest aggregation remain open. |
| 18 | Recovery | Deletion, Recovery, Purge, Erase and book revisions | Approval boundaries, reject, restore and expiry tests. Verify full purge, privacy conflicts and history retention. |
| 19 | Privacy | Access, Recovery.Restrict, Accounts.Security, RecoveryHold | Denied historical, shared media and export access. Definitive erasure and backup reconciliation blocked. |
| 20 | Administration | Infrastructure/Governance/Administration, GovernanceRoutes | Claim-scoped catalog write verified. Aggregate and account permission denial. No impersonation. |
| 21 | Portability | Publishing, ExportJob.Package | World archive contains one copy of each original and excludes sealed payloads. Broader portability completeness and all export scopes need review. |
| 22 | Localization | ProblemMiddleware, account preferences, Messages, CatalogItem | Arabic Problem Details, mixed-direction document rendering. Error text is status-level and field-level translations remain incomplete. |

## Validation ledger

- .NET SDK 10.0.302, runtime 10.0.16, C# 14. dotnet --info, tool restore, restore, dotnet build --configuration Release --no-restore passed with zero errors or warnings. Warnings remain errors with the .NET 10 default analyzer set.
- dotnet test --configuration Release --no-build ran with OC_BROWSER and OC_SCANNER. Product suite passed 47 tests with zero skipped and zero failed. Domain 13, Application 8, Architecture 8, Integration 18. The integration assembly includes seven legacy outbox checks, independent experiments, and SQL/host tests. SQLite exercises only the outbox mechanics. SQL Server 2022 Testcontainers applied the eight migrations and exercised direct constraints and transaction rollback. EF reported no pending model changes.
- Separate library validation initially exposed missing shipped API baselines, the outdated latestPatch assertion and unqualified visibility-filter bypasses. The old suite now verifies the actual latestFeature configuration, uses the matching reference API signatures and checks the product alongside the library for unrestricted filter removal. All production bypasses specify the ActorVisibility filter. The standalone Release build passed and all 323 library tests passed with no skips.
- A TestServer WebSocket exercised the SignalR handshake and subscription protocol. Invalid enrollment credentials, incorrect TOTP and immediate device revocation were tested. WebApplicationFactory live and ready checks, OpenAPI, authentication, tenant isolation, job recovery and host lifecycle tests passed. The actual worker started and shut down through its host. An offline Docker API returned 200 for live and OpenAPI and 503 for ready. The generated API snapshot contains 96 REST operations on 81 paths, plus health and the SignalR surface documented separately.
- Real ClamAV and FFmpeg processed an uploaded PNG. A separate native FFmpeg 9 experiment decoded a 64×64 HEIC/HEVC fixture and 128×96 H.264 MP4 to JPEG previews, and PCM WAV to MP3. These are format probes. Docker’s FFmpeg version differs. No universal codec claim.
- Chromium rendered mixed Arabic/English text in a rotated box and produced PDF bytes with a font resource. A SQL-backed export generated and served a book PDF. Both Linux images built. The worker needed libatomic1, an executable bundled Node runtime and the [recommended Playwright profile](https://playwright.dev/dotnet/docs/docker). A non-root, sandboxed, offline container probe produced a 10,432-byte Arabic/English PDF. Docker Compose configuration validated. A complete Compose data workflow has not been run.
- Earlier problems included incompatible NuGet pins and audit warnings, SQLite loading SQL-only DDL, differing Problem Details trace formats, and container browser launch failures. These were corrected. The scan of all nine product projects including transitives reported no known vulnerable packages from the configured sources. The source secret-pattern scan had no matches. This is not a penetration test or licensing audit.
- No load or P95 benchmark, remote GitHub Actions run, production SMTP send, live web push delivery, production SQL migration, cloud provisioning or deployment was performed.

## Build and Git impact

The central versions cover EF Core 10 and ASP.NET Identity/JWT/OpenAPI, FluentValidation, MailKit, QRCoder, Playwright, Serilog, OpenTelemetry, xUnit, WebApplicationFactory and SQL Server Testcontainers. The local EF tool matches EF Core. Microsoft.Bcl.Cryptography and SSH.NET were pinned after the initial restore flagged vulnerable transitives. No MediatR dependency is used by the product.

The unstaged tracked diff has 65 paths, 280 inserted lines and 2,865 removed lines before Git rename detection. An additional 165 untracked files include the relocated projects, original migration, generated migrations, test suites, reference baselines, deployment assets, and documentation. The tracked deletion count includes moves. See [all files](Changed-Files.md). No commit, push, merge or deployment.

## Acceptance and release decision

- [x] Inspected both repositories where available and recorded missing inputs.
- [x] Established the five project architecture and four test projects, dependency rules, SQL persistence, explicit migrations, CI, Docker and local instructions.
- [x] Addressed all 22 modules in code and mapped representative tests and gaps.
- [x] Verified representative security, memory, media, book, capsule, recovery and export workflows.
- [ ] Complete the approved requirement review against the missing source documents.
- [ ] Verify all remaining flows, failure cases, concurrency and production provider integrations.
- [ ] Resolve ownership, retention, final erasure, recovery, exceptional access, licensing, production operations and performance criteria before release.

**Blocked** decisions are listed in the [requirements register](../business/Decisions.md). **Deferred** work includes production provisioning and frontend editing, which are outside the master task. The next implementation action is to expand successful TOTP and recovery code coverage and exercise concurrent session changes and privacy/purge races and validate authenticated SignalR reconnection. Then finish the incomplete modules above against the approved documents. A backend release should stay on hold.


## Phase 05.1 · OC-MASTER-009 completion update

- Branch `codex/oc-be-012-phase-05-1-studio-completion` (`f38d23d`) completed backend workstreams A–E and G incrementally on top of merged `master` (`da3e76a`, PR #9): sliding-window rate limiting with `Retry-After` and session-scoped `/api/v1/live` partition, V2 `ChapterId` scoped regeneration and cancelled-job filtering in `Generation.Pending`, cross-size `POST /api/v1/books/{id}/preview` and V1→V2 restore normalization, bounded `StorageVersion = 1` page storage (`books.BookPages` + `books.BookElementKeys` + migration `20261227175624_BoundedPagesAndReadingRooms`), SQL-backed `collaboration.ReadingRooms` restart recovery and ephemeral opt-in `ReadMedia` sync, and cross-book/revision/draft QR impact counts.
- Verified Release build (`0` warnings/errors), zero pending EF migrations, upgrade/downgrade/idempotent catalog seed (`16/16`), Domain `21/21`, Application `8/8`, Architecture `9/9`, expanded SQL+Chromium Integration `26/26`, `scripts/inspect-print.py` `6/6`, and Docker SQL Server 2022 populated V2 backup + PITR restore `1/1`. See [OC-MASTER-009.md](OC-MASTER-009.md).
