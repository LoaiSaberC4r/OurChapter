# OC-MASTER-008 · Memory Book Studio backend review

This draft extends the server reviewed at `47bfb78b`. The paired client branch is [OurChapter-Frontend](https://github.com/LoaiSaberC4r/OurChapter-Frontend/tree/codex/oc-fe-008-phase-05-memory-book-studio). The client verification ledger tracks product acceptance. This branch is still under review.

## Contract and lifecycle

* The [inventory](../api/Operations.md) has 222 operations. The additions are shelf search (POST body), generation recovery, manifest, bookmark, requester-scoped print recovery and versioned QR retarget. Optional page revision reads serve historical spreads. The existing book version and operation ID guard draft changes. Command replay returns the prior receipt for the same fingerprint. A changed request under the same operation conflicts.
* Existing V1 pages can be viewed and printed without rewriting them. Binding and page details identify V2. Validation checks page identity, chapter and spread references, cover placement, visual bounds, attachment eligibility and strict schema boundaries. The server refuses an ordinary save that drops a V2 binding. Explicit restore can promote a V1 checkpoint while retaining page anchors. Duplicate legacy element IDs are disambiguated. Withdrawal filters apply to historical pages as well.
* A manual placement list preserves chosen order and item versions. Review generation proposals before accepting. Shelf metadata is scoped and paged in SQL. OPENJSON projects page metadata and single canvases. Availability of a media or QR ID is independently checked before use. A copied book receives separate live QR references. Old browser document navigations with HTML accept headers continue to the local scan page. JSON clients retain the authenticated API.
* ReadTogether and Point run on the authenticated hub. The server checks the current member and document and anchors reading to a revision. Invitations expire after five minutes. The joined session lasts 30 minutes from the last accepted action. These rooms are single-process and ephemeral. Restart loses the room. There is no multi-replica session synchronization. The durable draft is separate.

## Isolated rollout rehearsal

Use the pinned .NET 10 tool manifest. Restore packages and tools, then run `dotnet build OurChapter.sln -c Release --no-restore`. Set `ConnectionStrings__Database` only to a newly provisioned isolated database. Use `dotnet tool run dotnet-ef database update ReadingPositions --project src/OurChapter.Infrastructure --configuration Release --no-build`. The migrations run in order, StudioEditions (revision time and shelf index), then ReadingPositions (per-user per-edition bookmarks). Execute [the UTF-8 starter seed](../../scripts/studio-catalog.sql) with SQL error handling. The 16 original entries include six templates, six themes and four drawing/background assets. Installed definitions are left intact on repeat runs. No artwork from the reference pack ships with the service.

On a new SQL Express fixture the migration sequence MemoryCollaboration → ReadingPositions → MemoryCollaboration → ReadingPositions succeeded. Two seed executions inserted 16 and 0 rows. The fixture was dropped. This rehearses schema rollback before content changes. Back up and test recovery before a rollout. Drain writers and jobs, apply migrations and seed, then release server and matching client together with HTTPS PublicOrigin, SPA fallback for /qr and existing private media/worker configuration. Down migrations discard bookmark and timestamp data. Once V2 is written, old binaries cannot safely consume the new documents. Use a forward fix or restore the complete coordinated backup with an explicit plan for intervening edits. No deployment was performed.

## Local evidence and outstanding work

The focused Release run used a fresh SQL Express database, synthetic FFmpeg media and Chrome. Filter the solution by Studio, Canvas, StaticCanvasPrint, Generation, Startup and Architecture. Six domain, nine architecture and eight integration cases passed, zero skipped. See [domain checks](../../tests/OurChapter.Domain.UnitTests/StudioV2Tests.cs) and [HTTP checks](../../tests/OurChapter.IntegrationTests/StudioV2Flow.cs). The test environment uses OC_SQL_CONNECTION, OC_MEDIA_FIXTURES, OC_BROWSER and OC_STUDIO_REPORT pointing to an existing temporary directory. No mail is sent.

| Pages | Operations | p50 / p95 elapsed ms | Intercepted SQL commands | Added revision JSON bytes |
|---|---|---|---|---|
| 100 | 10 last-page changes | 67.1 / 144.5 | 120 | 1,356,600 |
| 500 | 10 last-page changes | 240.9 / 409.0 | 120 | 6,772,600 |

Ten small synthetic edits per size, nearest-rank percentiles. DATALENGTH on the ten new revision payloads excludes log, indexes and the current document. **WP-02 remains open.** Each change still stores the full revision. A page store with immutable checkpoints and coordinated search, dependency, backup, archive, restore and purge changes is needed to bound growth. No history has been truncated.

RepresentativeWorkload passed locally. Twenty book-page reads measured 16.9 / 22.0 ms p50 / p95. Five-way parallel requests measured 17.8 / 37.2 ms over 50 samples. Generation from 100 memories took 966 ms. The 500-page text PDF took 7,004.9 ms in one attempt. The 25-page photo PDF was 69,240,529 bytes and took 11,045 ms to export, download and inspect. Peak working set of the test process was 514,973,696 bytes. Other processes and the hosted configuration were outside this measurement. It cannot establish a memory limit or a comparison against the previous simultaneous workload. Live IIS, physical scans, large interactive sessions, shared media timing, interruption recovery and comparative capacity remain unverified.
