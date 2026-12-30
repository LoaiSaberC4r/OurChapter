# SQL Server persistence

One OurChapterDbContext uses SQL Server with Identity and explicit per-module configuration. Migration files and the model snapshot are under src/OurChapter.Infrastructure/Persistence/Migrations. The original dbo email table is preserved.

| Migration | Scope |
|---|---|
| 20260819161434 InitialTechnicalFoundation | Original dbo.EmailOutboxMessages and lease indexes |
| 20261221135335 IdentityAndJobs | identity accounts, sessions, refresh digests, challenges, governance audit, couple spaces and slots, system jobs |
| 20261221140016 Library | couple invitations, administration catalog, media assets and chunks, memories and tenant-aware associations |
| 20261221143456 Books | books, revisions, version numbers and operation IDs |
| 20261221143832 PublishingAndJourney | publishing exports and QR references, capsules, collaboration interactions, notification inbox |
| 20261221144029 Governance | recoverable deletions, approvals, privacy cases |
| 20261221144339 TenantPhotos | SQL-only composite FKs for tenant and photo type on primary and associated photos |
| 20261221144900 PushConsent | protected per-user push subscriptions |
| 20261221153127 PersonalizationAndCategories | Nullable start date, milestones, default snapshots, category recovery, creator and editor metadata, photo positions |
| 20261221153456 MediaProcessing | Digest, voice flag, duration, duplicate ID, capture metadata, upload activity |
| 20261221153928 RecipientAndPrintOptions | Capsule recipient mode, QR color and destination |
| 20261221154531 NotificationsAndSupport | Muted kinds, notice targets, unique device delivery attempts and support metadata |
| 20261221155227 GalleryProjection | Covering index for tenant, deletion state, date and UUID order |
| 20261221160357 BookActivityTimes | Creation and edit times for new book operations. Historical values remain nullable |
| 20261222094248 BookRedoTrail | Nullable list of further redo revision numbers. The current redo number and stored revision snapshots are preserved |
| 20261222123329 WorkerAndLibrary | Job control, operation receipts and results, normalized tags, saved filters, audit columns, artifact journal and reminder checkpoints. The backfill preserves embedded strings and deduplicates normalized associations. |
| 20261222123932 MediaAndPresence | Extracted media metadata, image hashes, session and shared presence data |
| 20261222124621 StorageAccounting | Daily usage and orphan observations |
| 20261222124907 ImportStaging | Private preview chunks and expiry |
| 20261222130650 RecoveryBoundary | Optional UTC recovery point and backup retirement timestamp |
| 20261222130840 SearchProjection | Persisted normalized title, location, body and category name with a filtered tenant and title index |
| 20261224115157 SearchAndRequestIntegrity | Request fingerprints for revisions and exports, normalized metadata and current book search lines |
| 20261224115701 MaterializeMemoryKeys | Trigger-maintained title, location and body keys, with existing title index preserved |
| 20261226085719 MediaLibraryCreatedIndex | Filtered descending created index for shared ready media library queries |
| 20261226153841 MemoryCollaboration | Memory collaboration indexes and constraints |
| 20261227124812 StudioEditions | Revision timestamps and shelf index for studio editions |
| 20261227124936 ReadingPositions | Per-user per-edition reading bookmarks |
| 20261227175624 BoundedPagesAndReadingRooms | Bounded `StorageVersion = 1` page tables (`books.BookPages`, `books.BookElementKeys`) and `collaboration.ReadingRooms` |
| 20261230173410 DatabaseSeedingTracking | Durable seed execution and bootstrap identity tracking table `[system].[DatabaseSeeds]` (`Key`, `Group`, `TargetId`, `Metadata`, `AppliedAtUtc`) for idempotent automatic seeding without adding metadata columns to business tables |

The new nullable request hashes distinguish old rows whose incoming payload cannot be reconstructed. Existing snapshots stay unchanged. A retry with an ambiguous pre-upgrade operation key receives 409. Reconcile the current resource before starting a new operation.

The books.ProjectSearch trigger replaces lines on snapshot or deletion changes. The key is (SpaceId, BookId, PageId, Position), with position −1 for chapter text. A composite foreign key removes only derived lines on hard deletion. The memories.ProjectSearch trigger refreshes normalized fields in the same transaction. EF uses trigger-compatible writes on both tables. Do not enable direct OUTPUT without INTO on these targets. Backfills visit books eight at a time and memories 100 at a time. Migration locks and log usage can span the whole upgrade. Rehearse with representative data and budget space for the rebuild. Verify both triggers alongside the EF model, since model drift alone cannot detect a missing trigger.

TenantPhotos narrows the asset kind to 20 characters. The known values are photo, video, audio and attachment. Review out-of-band data before any existing database upgrade. Two manually authored foreign keys use a stored computed discriminator and unique index because a personal asset has a nullable tenant and EF alternate keys cannot represent it. Keep these constraints during future schema changes.

Unique normalized email, member user key, checked slots 1 and 2, filtered pending invitations, unique refresh digests, memory join keys, favorite uniqueness, revision and operation keys, approvals and job identity are enforced in SQL. The aggregate ensures that a memory has at least one category and exactly one primary from its associated photos. These cross-row cardinalities require the application write path. Shared content has no database cascade delete.

Generate a reviewable script before applying an upgrade when running with `DatabaseInitialization:ApplyMigrationsOnStartup = false`. EF reads the [API settings](../development/Runbook.md#native-hosts) directly. When `DatabaseInitialization:ApplyMigrationsOnStartup` is `true`, `OurChapter.Api` applies pending migrations on startup under a SQL Server `sp_getapplock` lock; `OurChapter.Worker` never runs automatic migrations or seeding.

```powershell
dotnet ef migrations list --project src/OurChapter.Infrastructure --configuration Release --no-build --no-connect
dotnet ef migrations script --idempotent --project src/OurChapter.Infrastructure --configuration Release --no-build --output "$env:TEMP/ourchapter.sql"
```

Run database update only for a deliberately selected development database. Keep deployment migration privileges separate from the runtime account. Follow the security restore procedure before reconnecting a restored database.
