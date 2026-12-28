# OC-MASTER-009 · Phase 05.1 backend completion review

**Draft PR for review — visual sign-off and live provider verification remain open on the paired frontend and hosting environment.** This incremental completion builds on merged `master` (`da3e76a1ed68aa0e6902fb3243840ea6d178772e`, PR #9) on branch `codex/oc-be-012-phase-05-1-studio-completion`. The paired frontend branch is [OurChapter-Frontend](https://github.com/LoaiSaberC4r/OurChapter-Frontend/tree/codex/oc-fe-009-phase-05-1-studio-completion). All historical `OC-MASTER-008` evidence remains intact.

## Summary of confirmed root causes and server changes

1. **Workstream A · Reliability & rate limiting (`src/OurChapter.Api/Program.cs`, `ProblemMiddleware.cs`)**:
   - **Root cause**: Baseline grouped live runs hit 14 × `429` in a single round because SignalR LongPolling (`/api/v1/live`) shared the `regular` 300/min bucket alongside 2.5 s client room polling and redundant workspace/revalidate reads, while `FixedWindowRateLimiter` with `QueueLimit = 0` omitted `Retry-After` metadata (previously hardcoded or missing) and caused synchronized window cliff bursts.
   - **Fix**: Preserved existing `regular` (300/min), `exports` (60/min), `generation` (40/min), `search` (120/min), `imports` (60/min), `auth` (30/min), and `recovery` (12/min) ceilings without blanket increases. Switched partitions to `SlidingWindowRateLimiter` (1 min, 6 × 10 s segments, `QueueLimit = 0`), emitted explicit `Retry-After` headers and sanitized `X-Correlation-ID` + pseudonymized rate/failure logs (zero bodies, tokens, notes or media), and isolated `/api/v1/live` into a dedicated session-scoped `live` (300/min) partition matching `uploads`.
   - **Historical create-500 note**: The prior Phase 05 single create-500 could not be reproduced across 26 integration tests, 2 consecutive live rounds (12/12 tests, `0` 5xx), or 2× full capacity runs (`0` 5xx). Consistent with Phase 04.1 telemetry, one transient 19–30 s SQL stall during an intermediate diagnostic run was consistent with local SQL Express memory-grant pressure on a shared host and did not recur under isolated lock observation (`sql-waits.log` empty, `0` 5xx). Recorded honestly as un-reproduced for a server code bug.

2. **Workstream B · Regeneration, cross-size preview & equivalent routes (`Generation.cs`, `Composer.cs`, `Studio.cs`, `LayoutPreview.cs`, `PublishingRoutes.cs`)**:
   - **B1**: Scoped regeneration (`page`, `photos`, `chapter`, `layout`, `cover`, `theme`) matches stable V2 `ChapterId` (falling back to legacy chapter text only when unambiguous on V1 books), never rewrites same-named sibling chapters, and preserves locked elements, annotations, panorama pairs, and custom work. Fixed `Generation.Pending()` to join `system.Jobs` and exclude cancelled/failed jobs (`!j.Cancelled && !j.CancelRequested && !j.Failed`) so cancelled Quick Book/regeneration jobs do not mask active jobs after reload.
   - **B2**: `POST /api/v1/books/{id}/preview` supports previewing an explicit historical `revision` at proposed `size`/`landscape`, excludes layout previews from requester recent published exports (`GET /api/v1/exports/books/{id}`), normalizes legacy V1 revisions to V2 deterministically during cross-size restore, and keeps strict exact-page validation in `LayoutPreview.RequireReady`.
   - **B3**: `GET /api/v1/books/{id}/chapters` returns ordered V2 `Binding.Chapters` (with V1 fallback); `BookView` exposes true `Editions`, `CanUndo`, `CanRedo`, and `RevisionInfo` exposes `AuthorName` and `Edition`.

3. **Workstream C · Bounded V2 draft persistence (`Book.cs`, `BookPage.cs`, `BookElementKey.cs`, `Studio.cs`, `BookPageReader.cs`, migration `20261227175624_BoundedPagesAndReadingRooms`)**:
   - Additive schema adds `books.BookPages`, `books.BookElementKeys`, `StorageVersion` (`0` = legacy V1, `1` = page-backed V2), `PageCount`, `ChapterCount`, `CoverMediaId`, `PayloadBytes`, per-page search projection trigger `books.ProjectPageSearch`, and idempotent resumable batched backfill for existing V2 books.
   - `PUT /api/v1/books/{id}/pages` (`Studio.PageBounded`) validates and writes only the modified `BookPages` row, diffs `BookElementKeys` for that single page, keeps `books.Books.Snapshot` as a compact ~245-char header, and writes delta revisions (checkpoint every 64 qualifying edits). Full document materialization occurs only at explicit structural/checkpoint boundaries.

4. **Workstream D & E · Concurrent authoring & SQL-backed Reading Together (`BookHub.cs`, `PresenceMonitor.cs`, `ReadingRoom.cs`)**:
   - `BookHub.Point` pushes remote partner cursor coordinates with display name to peers.
   - Added expiring `collaboration.ReadingRooms` table storing only essential session references (space, book, session, host, guest, controller, revision, anchor page, sequence, expiry — zero media bytes, URLs, or note text). Revalidates membership and page anchor on process restart/recycle, emits scoped `"reading"` partner notices on invite, and adds ephemeral dual opt-in `ReadMedia` timeline sync (consent resets on restart/disconnect/solo opt-out).

5. **Workstream G · Accurate QR impact (`Publishing.cs`)**:
   - `GET /api/v1/qr/{id}` (`TargetInfo`) computes exact cross-book (`Books`), cross-revision (`Revisions`, including delta-reconstructed revisions), and active draft (`CurrentDraftBooks`) placement counts alongside versioned retarget and immediate 404 revocation.

## Contract and migration verification

- **OpenAPI & Operations inventory**: `docs/api/openapi-v1.json` and `docs/api/Operations.md` updated at `1171c5e` (`222` REST operations, `141` schemas, zero breaking removals). Final backend code commit: `f38d23dcaa4efaa2aeb00ef9f36267720a7a6bb8`.
- **EF model check**: `dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/OurChapter.Infrastructure --configuration Release --no-build` reported zero pending changes.
- **Migration & seed rehearsal** (disposable SQL Express):
  - `ReadingPositions` → `BoundedPagesAndReadingRooms` → `ReadingPositions` → `BoundedPagesAndReadingRooms` all succeeded cleanly.
  - `scripts/studio-catalog.sql` executed twice consecutively: Pass 1 = `16` rows, Pass 2 = `16` rows (idempotent).
  - **Rollout & downgrade notes**: Drain writers and workers before cutover; take and verify a coordinated SQL + private-storage backup first; apply `BoundedPagesAndReadingRooms` (which runs idempotent batched backfill for existing V2 rows) and `studio-catalog.sql` before releasing paired server and client binaries. After `StorageVersion = 1` V2 writes occur, do not run down-migrations on live data; use forward fixes or coordinated backup restore with `RecoveryHold=true`.

## Exit C · Bounded draft persistence benchmarks (baseline vs patched)

Measured on disposable SQL Express (`OurChapter.IntegrationTests`, Release) comparing pre-change `master` (`da3e76a`) against `codex/oc-be-012-phase-05-1-studio-completion`:

| Scenario | Metric | Baseline (`da3e76a`) | Patched (`StorageVersion=1`) | Improvement |
|---|---|---:|---:|---|
| 100 pages · 10 single-page edits (`StudioDraftWorkload`) | p50 / p95 ms | 34.2 / 60.6 | 16.2 / 31.2 | 2.1× / 1.9× faster |
| 500 pages · 10 single-page edits (`StudioDraftWorkload`) | p50 / p95 ms | 197.5 / 15,137.8 | 14.4 / 49.9 | 13.7× / 303× faster |
| 500 pages · working-copy write per edit | Working-copy payload | ~340,637 chars full rewrite | 245-char header + 1,362-byte single `BookPages` row | ~250× smaller write |
| 500 pages · 10 history deltas | `Revisions.Snapshot` bytes | 14,580 | 14,580 (14,662 in Exit C suite) | Preserved |
| 132 qualifying edits (20p, crossing 3 checkpoints: 64 & 128) | p50 / p95 ms | N/A | 21.4 / 28.1 | 94,589 delta chars + 41,355 checkpoint chars; reorder/undo/redo/finalize/reopen passed |

## Executed test suites (per-run, non-overlapping counts)

- `dotnet build OurChapter.sln -c Release`: **0 warnings, 0 errors**.
- `OurChapter.Domain.UnitTests` (Release): **21/21 passed, 0 failed, 0 skipped**.
- `OurChapter.Application.UnitTests` (Release): **8/8 passed, 0 failed, 0 skipped**.
- `OurChapter.ArchitectureTests` (Release): **9/9 passed, 0 failed, 0 skipped**.
- `OurChapter.IntegrationTests` (SQL Express + Chrome + synthetic media, expanded Phase 05 + 05.1 filter): **26/26 passed, 0 failed, 0 skipped** (includes all 7 new `Phase051Flow` tests: rate-limit `Retry-After`, V2 `ChapterId` regeneration, cross-size transitions & V1→V2 restore, Exit C 100p/500p/132-edit persistence, SQL Reading Together restart recovery + opt-in media sync + 30m clock expiry, accurate QR cross-book/revision/draft impact).
- `scripts/inspect-print.py`: **6/6 assertions passed** (A4 static, square static, standalone QR PNG decode, A5 landscape mixed-script + embedded fonts + dynamic PDF QR decode, RTL panorama pair crop, single-half crop; zero hidden text).
- Docker populated V2 backup & PITR verification (`OC_BACKUP_CHECK=1`, SQL Server 2022 container + `/oc-exchange` + Chrome): `PopulatedV2BookBackupAndRestorePreservesDeltasRevokedMediaAndPrint` **1/1 passed** (53 s) — verified full encrypted backup, isolated restore + `DBCC CHECKDB`, point-in-time `STOPAT` restore, V1 coexistence, V2 delta reconstruction, revoked media placeholder filtering, and post-backup historical PDF print.
- Paired frontend live & capacity verification: see [OurChapter-Frontend OC-MASTER-009.md](https://github.com/LoaiSaberC4r/OurChapter-Frontend/blob/codex/oc-fe-009-phase-05-1-studio-completion/docs/verification/OC-MASTER-009.md) and [OC-MASTER-009-resources.md](https://github.com/LoaiSaberC4r/OurChapter-Frontend/blob/codex/oc-fe-009-phase-05-1-studio-completion/docs/verification/OC-MASTER-009-resources.md).
