# OC-MASTER-004 backend finalization

## Scope and provenance

The verified candidate is `d86d6e596a67209fad908ecd3235028d46de3a57` on [codex/oc-master-004-backend-finalization](https://github.com/LoaiSaberC4r/OurChapter/tree/codex/oc-master-004-backend-finalization). The branch began at clean master `79bc8c8b1046af1addf04c31edd6d8008ca66dcd` after [PR 2](https://github.com/LoaiSaberC4r/OurChapter/pull/2). Fetching origin/master and comparing both directions gave 0/0. The first implementation commit is `855edf3`. The second, `df5407d`, adds stream and authentication metadata, the memory export bound and stronger media and live checks. The final test commit `67f4faa047a95e4ce973866d7012fd3166495f03` limits disposable SQL memory and distinguishes cold startup from the publication barrier. The sole change between the local and hosted candidates is the CI workflow. The documentation commit can be identified with `git log -1 --format=%H -- docs/development/OC-MASTER-004.md`.

On 2026-12-24 all 11 original CMP-DOC-00 through CMP-DOC-10 files were located outside Git. Files 00–03 were in Downloads and 04–10 in the owner's local planning folder. SHA-256 matched every [recorded fingerprint](../business/Decisions.md). An independent ID and text comparison matched all 177 REQ and 15 NFR scope strings to CMP-DOC-02. No planning file was changed. CMP-DOC-09's 2026-12-02 assessment is historical. [Business decisions](../business/Decisions.md) retain BR-01 through BR-15 and D16 through D27.

The [traceability matrix](Requirement-Traceability.md) maps the rules, implementation and focused evidence for each row. It covers 22 modules. A backend check of persisted metadata does not exercise a client. The owner authorized publishing the dedicated branch and its GitHub Actions evidence. Phase 18 here includes no frontend, production migration, deployment, real delivery, physical printing, partner replacement or change to the standalone BuildingBlock library.

## Findings

Paths below use project-relative file stems. Each regression names an integration case or a test file unless indicated otherwise.

| ID and severity | Observation and cause | Remediation and scope | Evidence |
|---|---|---|---|
| FIX-01 High | Run 10 saw a missing temporary file. The test installed an UPDATE trigger on Artifacts. SQL Server error 334 rejected EF OUTPUT without INTO, so rollback cleanup could remove bytes before the polling assertion. | ProcessRecovery holds a shared lock on the exact export, observes the named child blocked on the SQL write, kills it, rolls back the gate and verifies the journal, lease, timestamps, length and digest. JobPump rechecks expiry before promotion. StorageMaintenance reconciles completed jobs without waiting for the idle threshold. | WorkerProcessDeathAfterStagingLeavesOneRecoverableExport, RenameBeforeRollbackCannotPublishOrDeleteARecoveredArchive, WorkerRaces and DownloadRaces. See timeouts below. |
| FIX-02 High | Missing Linux dependencies led to silent skips. Run 11 also exhausted the runner disk during SQL setup. | ci.yml reserves space, pulls SQL, builds all three hosts, prepares the browser and codecs, generates media, waits for scanner health, mounts only the SQL exchange, checks reports and repeats the process boundary. ComposeSmoke adds the Linux host gateway. | check-results.py rejects skips, absent suites, incomplete measurements and missed regular-request thresholds. Run 12 passed the full gate. |
| FIX-03 High | PrintRenderer replaced saved artwork with marker characters. Standard resolution estimates used a different thumbnail dimension. | Canvas.Element.Primitive and PrintRenderer use local vectors, encoded glyphs, fitted images and configured thumbnail size. Layouts copies validated published artwork and Studio checks catalog version at commit. No change to schema 1. | StaticCanvasPrint, AdminFlow, BookRaces, SharedMultimediaSurvivesStudioAndAuthorizedPrint, inspect-print.py. |
| FIX-04 Medium | Recovery and Sessions loaded every outstanding publication, retaining the history and issuing tracked updates. | PublishingModel updates the entire eligible space or personal scope in the enclosing transaction, excludes already revoked rows and increments each version. Existing SpaceId/Until index retained. | HistoryWorkload checks 2,000 queued rows and a completed ZIP. WorkerRaces and DownloadRaces check revocation around publication and transfer. |
| FIX-05 Medium | Ranked reads repeated normalization and parsed page JSON. Even persisted memory expressions incurred high CPU on the sample. | Search, SearchMaintenance and two migrations materialize normalized values and index current page lines by tenant and book. Search joins current membership and visibility. Mutation and rebuild share the trigger. | Upgrade, BulkPreservesIndependentOutcomesAndSearchBoundaries, ExplorerFlow and HistoryWorkload. Actual SQL plans and IO below. |
| FIX-06 Medium | Tag offset scans retained tracked links across all batches. Clearing EF state could leave SQL effects from a rejected batch item. | TagManager and AdvancedModel use 100-ID keysets and bounded tracking inside one transaction. BatchJob rolls back to an item savepoint before persisting a rejection. | TagRacePreservesAssociationsAcrossDeletionAndRestore, HistoryWorkload, bulk outcome and import tests. |
| FIX-07 Medium | ExportJob repeatedly resolved identical references across revisions and issued multiple checks per copy. Split includes could buffer a whole memory collection. | Current authorization is checked by a combined query. Studio batches media lookups. ExportJob uses keysets of 128 memories, four books/revisions and 64 descriptors, revision ceilings, one 128 KiB copy buffer and original length/digest checks. | HistoryWorkload checks all 1,101 memories, 120 revisions and one shared original. AdvancedFlow reimports a multi-chunk archive. |
| F08 High | FFmpeg 6 in the former Worker image rejected a valid HEIC source. The scanner also returned Heuristics.Limits.Exceeded.MaxScanTime for the 500 MB padded MP4 after about 120 seconds. | Worker.Dockerfile uses .NET 10 on Ubuntu 26.04 with FFmpeg 8. Scanner.Dockerfile sets 480,000 ms and retains AlertExceedsMax. Incomplete scans still deny access. | Direct image decode, AllApprovedContainersPreserveOriginals, DecimalUploadBoundaries and VoiceRecordingAppliesDurationLimitToDecodedContainer. |
| F09 Medium | Book and print replay could reuse a receipt after the request changed. | Studio, SourceChanges, Layouts, Generation and Publishing persist request fingerprints. Quick Book fingerprints the request before generating IDs. Ambiguous legacy book and PDF replays conflict. Existing records remain readable. | BookRaces, generation acceptance, preview and StaticCanvasPrint replay assertions. |
| F10 Medium | Imported voice files could lose the voice flag or reuse ordinary audio with matching bytes. Duplicate manifest IDs were ambiguous. | ImportReader and Imports carry the flag through staged processing and deduplication, reject duplicate source IDs and default absent flags to false for legacy files. | ExportArchiveReimportsThroughScanAndDerivativePipeline verifies voice metadata and original bytes in another space. |
| F11 Medium | A waiting import could defer forever without exhausting attempts. Job timing and retries were hard to observe. | JobPump limits asset waiting by job age, retains normal bounded retries and exposes delay, duration, retry and outcome metrics. | WorkerRaces captures actual export retry and success with a MeterListener. JobTests checks terminal failure. |
| F12 Medium | Concrete volume bindings in workers could diverge from application reads. OpenAPI omitted bearer requirements and range responses. | IPrivateVolume binds the filesystem workspace and atomic promotion to the same IObjects provider. ApiContract uses endpoint metadata and describes binary responses. | VolumeRegistrationControlsBothStagingAndAuthorizedStreams, Startup, contract generation and protected range checks. |

## Feature matrix

| Modules | Backend checks and boundaries |
|---|---|
| M01 Accounts, M02 Couple | AccountFlow, Flows and MembershipRaces cover verification, reset, protected TOTP and recovery, refresh reuse, revocation, invitation races and capacity. MembershipFlow and AdvancedFlow cover shared deletion versus personal erasure. |
| M03 Personalization, M04 Categories, M05 Memories | ExplorerFlow, CategoryFlow and MembershipFlow check shared profile edits, dates, independent category defaults and replacements, creator/version, distinct photo references and primary selection. |
| M06 Media, M07 Explorer | FormatFlow and WorkerRaces exercise upload, scanning, originals, derivatives, cancellation and retry. ExplorerFlow and AdvancedFlow cover timeline, favorites, hidden categories, normalized search, bulk outcomes and isolation. |
| M08 Books, M09 Studio, M10 Multimedia | BookRaces, StudioWorkflow, AdvancedFlow and AdminFlow cover live vs copied content, proposals, source changes, history, catalog retirement, static and playback fields. REQ-M10-009 checks visible external video, no audio extraction and non-recallable copy flags. Player behavior and licensing require separate acceptance. |
| M11 Collaboration, M12 PDF, M13 QR | RealtimeFlow checks separate hosts, switching, reconnect and loss of access. REQ-M12-005 uses raster and structural comparisons. REQ-M13-001 uses media references for audio, voice and video, plus memory, gallery, book and external references. A decoded QR resolves through the authenticated API. |
| M14 Rediscovery, M15 Capsules, M16 Statistics | NoticeFlow, ExplorerFlow and Benchmark verify local dates, filters, location and aggregate definitions. REQ-M15-002 covers letter, voice, ordinary audio, video, memory and book in all four partner/both × restricted/unrestricted restart combinations. |
| M17 Notifications | REQ-M17-001 covers the SignalR unread stream, REST read, read-all, dismiss, aggregation and current destination access. REQ-M17-002 exercises encrypted Push at a controlled HTTP transport, withdrawal, retry, invalid subscriptions and the durable mail outbox with a controlled sender. No real user mail or provider acceptance. |
| M18 Recovery, M19 Privacy | DependencyFlow, MembershipFlow, AdvancedFlow and WorkerRaces exercise holds, restore, erasure, withdrawal and backup isolation. REQ-M19-008 has a rights notice and a private access model. Legal compliance and organizational use of data require independent review. |
| M20 Administration, M21 Portability | REQ-M20-004 covers catalog validation and copied designs, including retired assets. AdminFlow verifies specific permission checks. AdvancedFlow and Benchmark exercise world, scoped and personal archives, import confirmation and reversal safety. No impersonation. |
| M22 Localization | REQ-M22-001 and 002 cover stable localized validation, catalog metadata, language and direction contracts and mixed-script print. Website translation, fonts on client devices, keyboard and responsive layout remain client-owned. |

NFR-11 now exercises the shared volume binding and architecture boundaries. The worker still requires a private file-compatible workspace. NFR-14 uses the OurChapter meter and ActivitySource with bounded metric dimensions, health probes, failure codes and correlation. Live monitoring and alert routing require a collector. NFR-12 remains client-only.

## Verification method

Windows 10 build 19045, Xeon E5-2630 v3 at 2.40 GHz, 16 logical processors, 17,098,506,240 bytes of RAM. Docker Desktop 4.46, Linux amd64 engine 28.4.0 with a 7.72 GiB VM. SQL Server 2022 Testcontainers used `mcr.microsoft.com/mssql/server:2022-latest`. Windows SDK 10.0.302, runtime and EF CLI 10.0.16, Edge 159.0.4402.78, native FFmpeg 9, ClamAV 1.5.4, Python 3.13.7. Final Windows gate used DOTNET_PROCESSOR_COUNT=4 and MSBUILDDISABLENODEREUSE=1. The scanner was loopback-only on 13311. All names and content were synthetic. Backup used an isolated mount and key directory. No secrets or private payloads are needed to reproduce these checks.

See the [full runbook](Runbook.md#full-backend-verification) for setup and the [workflow](../../.github/workflows/ci.yml) for Linux commands. Below, $out is an empty private scratch directory per run. Baseline used the same .NET commands without the full OC_* opt-ins. The release suite used a healthy project scanner, OC_BROWSER, OC_MEDIA_FIXTURES generated with --large, OC_REPORT_DIR, OC_OPENAPI, OC_TEST_COMPOSE_PROJECT, OC_SCANNER and OC_BACKUP_CHECK=1.

```powershell
dotnet tool restore
dotnet restore
dotnet build OurChapter.sln -c Release --no-restore
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/OurChapter.Infrastructure --configuration Release --no-build
dotnet tool run dotnet-ef migrations script --idempotent --project src/OurChapter.Infrastructure --configuration Release --no-build -o "$out/migrate.sql"
dotnet list OurChapter.sln package --vulnerable --include-transitive --no-restore
docker compose -p oc004check config --quiet
docker compose -p oc004check build api worker scanner
dotnet test OurChapter.sln -c Release --no-build --logger trx --results-directory "$out/results"
python scripts/check-results.py "$out/results"
python scripts/inspect-print.py
./scripts/update-api.ps1 -Document $env:OC_OPENAPI
git diff --exit-code -- docs/api/Operations.md docs/api/openapi-v1.json
```

The initial and final restores and Release builds succeeded with zero compiler warnings and errors. Both model checks reported no changes. The transitive audit reported no known vulnerable packages in the configured sources for all nine projects. This check covers NuGet metadata only. The final production sources built all three Docker images. FFmpeg in the Worker decoded the generated HEIC with `-v error -f mov -i /fixtures/photo.heic -frames:v 1 -f null -`. The final test-only commit leaves these build inputs unchanged.

### Baselines and unsuccessful runs

- [Post-merge run 10](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51572980538), job 159395952012, test artifact 17761958357. Restore, build and model succeeded. ProcessRecovery failed at the temporary-file assertion on line 59. The image steps were skipped.
- [Branch run 11](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51589869820) at 67f4faa, job 159452323452, evidence 17770091187. All three images built. Dependency installation, the decoder and scanner checks succeeded. The Ubuntu runner reported 4 MB of free space, then the SQL image was unavailable during fixture initialization. Integration reported 10 passed, 93 failed and zero skipped, for 43 passed and 93 failed across all projects. The crash repeats were blocked. Commit d86d6e5 reserves disk on the disposable GitHub VM by removing unused Android and Haskell tools and discarding build cache after image creation. It pulls the SQL image explicitly and reports free space before testing. These cleanup steps do not run on a developer's workstation.
- The local 79bc8c8 default run skipped 17 dependency-backed tests. These included browser and print cases, scanner and media cases, capsule, backup, Compose and load tests. The unmodified Linux process case passed once. Instrumenting the same checkout in an isolated Linux SDK container to observe the attempted update and record only the SQL error number reproduced the missing-file failure with 334. No diagnostic patch was retained.
- Development runs exposed the original scanner time ceiling, an interrupted scanner-dependent subset, a Windows testhost lock during an overlapping build and missing binary OpenAPI response content. These intermediate results do not count toward the release gate.
- An earlier Windows run at 855edf3 timed out during the Compose liveness probe and while waiting for the worker lock. During overlapping runs the Docker engine restarted, both disposable SQL containers exited with 255 and the scanner disappeared. The interrupted integration runs recorded 93 passed / 9 failed at 855edf3 and 53 passed / 9 failed at df5407d before abort. The SQL disconnection affected tag merge and subsequent account setup. An interrupted Linux build produced no test result. No specific VM crash cause was established. Docker Desktop was started again. Only the dedicated disposable services and test hosts were used for recovery.
- 67f4faa caps each disposable SQL instance at 2,048 MB. An initial serial attempt on 67f4faa then lost SQL connectivity while Docker reported a manual pause. The integration host was stopped with 16 passed and 7 failed out of 23 executed. The release checker rejected its TRX. Once Docker was running again a fresh suite used a new SQL container. Cold API startup has a bounded readiness phase with a live-container check. ProcessRecovery distinguishes the first SQL connection from the 40-second lock barrier. Passing requires the actual blocked write, a matching persisted journal, retained staging bytes and recovery after child termination. An elapsed timer alone never authorizes the kill assertion.

### Integrity and authorization

The clean script rehearsal executes the idempotent batches twice on the same new database, compares the 23 migration IDs both times and runs DBCC CHECKCONSTRAINTS. The populated rehearsal starts with PushConsent, preserves a leap-day space, introduces prior book and memory data at BookRedoTrail, advances through the merged SearchProjection state and migrates to the candidate. Assertions cover stored revision bytes, derived search results, normalized tags, audit and version data. The isolated backup path establishes FULL recovery, verifies both full and STOPAT restores, checks the expected point and verifies scratch database cleanup. There is no promotion of a restored copy.

The authorization review covered API policies, actor binding, query filters, streams, workers, raw SQL and administration. The page and search SQL include tenant and member joins. Maintenance bypasses require a validated scope or a system purpose such as reminders, aggregate administration, reconciliation, erasure or a restricted backup. Capsule reads bind the permitted recipient and exact enclosed file. Confirmed writes require versions or guarded operation receipts. Notifications resolve current targets before navigation. Download checks recur every 256 KiB. Revocation cannot retract already delivered bytes.

Journal prepare precedes promotion. A crash before journaling leaves random, inaccessible staging for conservative orphan cleanup. A journaled unpublished job must retain its source until an eligible retry. The process case kills the real child during the gated update. A transaction interceptor injects the distinct failure after rename and before commit. Retries and sweep must leave one authorized logical publication, one completion notice and intact bytes. Stale-lease, session termination, withdrawal and privacy cases exercise authority loss. These checks do not claim exactly-once physical execution or a hard power-loss test of every filesystem operation.

The API inventory is generated from the test host. Startup compares registered verbs and route patterns, authentication metadata and the seven anonymous endpoints against the runtime document. update-api.ps1 resolves local schema references, requires 203 operations and validates success responses. The inventory describes required access and the common error contract is in [API conventions](../api/README.md). Detailed permission and invalid-input tests are representative. This is not a separate adversarial test of every possible body for every route.

### Fidelity and media

The synthetic A4 Standard and square High Quality tests select a single saved page from revision 1. At 144 dpi the inspection checks page size within 1 mm and selected interior and exterior samples within eight levels per RGB channel. It checks frame inset, transparent edges, rotated diamond over an ellipse, heart, star, background, image containment, text angle and excluded notes. A5 landscape checks 593–598 × 417–423 points, mixed Chapter/ذكرى text, embedded fonts, images, the approved link and a QR decoded from a 240 dpi raster. The multimedia case checks fallback text, video poster and suppression of hidden notes. Browser code runs sandboxed and offline, with JavaScript disabled and only allowlisted object requests fulfilled.

The suite exercises 15 containers, original byte equality and partial playback reads. Boundary files use legal padding or repeated synthetic text to separate size from codec complexity. Each declared maximum plus one byte is rejected. Additional cases cover 20 descriptors versus 21, 100 distinct ready photo references versus 101, an explicit primary, 1,800 versus 1,801 decoded voice seconds, and a 500-page document. The 100-photo case seeds ready database IDs with copies of a tiny JPEG. The photo-heavy case uses 12 separate generated photographs across 25 image pages. Neither case establishes a 500-page album with 100 full-size photos per page.

## Performance

The comparison uses the same developer machine and SQL Server edition. The before run used production code from 79bc8c8 with the benchmark counters and synthetic seed added for measurement. Some baseline samples overlapped Linux or Docker work. The final suite ran separately with the SQL memory limit described above. Timing changes, especially login and filesystem work, are sensitive to host load. The measurements describe local performance only.

### Regular API requests

RepresentativeWorkload seeded 1,000 memories across ten locations and a 500-page book. One warm-up preceded 20 timed requests per single route. The concurrent groups used ten rounds of five reads and 20 rounds of two reads plus one versioned edit. The larger two-space test warmed a mixed Arabic/English query before ten calls at offset 1,050. The table gives nearest-rank P50 / P95 / P99 in milliseconds. For ten or twenty observations P99 is the maximum. A dash indicates no matching baseline sample.

| Sample | Final n | Before | Candidate |
|---|---:|---:|---:|
| login | 20 | 166.1 / 4508.5 / 7740.7 | 134.3 / 140.4 / 140.6 |
| gallery | 20 | 9.6 / 14.1 / 18.4 | 7.3 / 9.1 / 9.9 |
| category | 20 | 8.5 / 9.6 / 10.1 | 7.4 / 8.3 / 8.5 |
| media | 20 | 7.9 / 8.7 / 9.2 | 7.6 / 8.6 / 9.4 |
| book-page | 20 | 19.2 / 22.6 / 22.9 | 18.5 / 20.7 / 21.7 |
| stats | 20 | 19.5 / 21.5 / 22.5 | 20.0 / 22.1 / 22.4 |
| search | 20 | 199.3 / 241.1 / 266.3 | 80.8 / 89.8 / 94.1 |
| activities | 20 | 8.9 / 13.6 / 15.6 | 8.9 / 11.5 / 13.3 |
| five-parallel | 50 | 11.0 / 44.0 / 44.3 | 16.0 / 50.0 / 61.5 |
| two-reads-one-write | 60 | — | 19.3 / 49.8 / 60.1 |
| mixed search, offset 1,050 | 10 | — | 109.3 / 123.5 / 123.5 |

The highest measured regular group P95 was 140.4 ms. All 280 timed requests completed without errors. This target excludes whole-history maintenance, generation and file jobs.

### Larger history

HistoryWorkload used separate accounts in two spaces, 1,100 tagged memories plus the original, 550 existing target links, 12 books with ten revisions of ten pages each, one shared photo and 2,000 additional queued publications. Search is the sum of ten requests. The other rows are single executions. Each cell reports elapsed milliseconds, EF command count, and process-wide allocated bytes during the interval. The synchronous tag timings include the request and provide an upper bound on the transaction window. SQL lock waits were not measured independently.

| Work | Before ms / commands / allocated bytes | Candidate ms / commands / allocated bytes |
|---|---:|---:|
| mixed-search | 31757.5 / 111 / 25467200 | 1109.9 / 110 / 25233096 |
| rename | 9867.6 / 96 / 64363704 | 4207.3 / 87 / 70578224 |
| merge | 11048.9 / 136 / 87108288 | 6038.9 / 143 / 85414416 |
| archive | 2577.5 / 209 / 47430144 | 796.6 / 125 / 40077584 |
| revoke | 3458.8 / 58 / 31738248 | 95.6 / 11 / 597752 |

Cumulative test-process peak working set at archive time was 851861504 bytes before and 1750945792 bytes in the candidate. The counters include other activity in the test process. The final process also exercised hundreds of MB of additional media boundaries. The peak cannot be attributed to an individual operation. Tag flushes trade extra saves for a bound on retained entities. All links must remain atomic, so a 1,100-item rename or merge can still hold locks for seconds. An intermediate build before the 128-memory split-query bound used 101 archive commands and 38,497,312 allocated bytes. The smaller memory batches deliberately spend additional queries to limit collection buffering. ZIP entry names, reference sets and the manifest still scale with archive size. Each book has a revision ceiling. This is a live authorized export, without a global database point-in-time guarantee.

The plan probe replays captured SQL on synthetic data with STATISTICS IO and XML. Before materializing the memory keys, the ranked memory statement took 2,577.1 ms at 2,228 logical reads. The candidate measured 87.3 ms at 2,231 memory-table logical reads, and the page projection took 6.0 ms at 42 SearchLines reads. Similar read counts and lower elapsed time are consistent with avoiding repeated normalization. Tenant seeks, filtering and sorting remain. Substring matching still needs inspection within the selected scope. The probe records physical operators and IO separately from HTTP timing. No speculative full-text service or extra publication index was added.

### Job and file measurements

| Workload | Observed result |
|---|---|
| 100-memory proposal | 1,261 ms including queue drain |
| 500-page PDF | 9.7 ms to claim, 7,372.9 ms execution, 7,412 ms total drain. One attempt and zero failed attempts |
| 12 photographs | 34,550,511 bytes in total, largest 15,166,283. Upload, scan and derivatives took 21,096 ms |
| Album | Generation and acceptance took 365 ms. The 25-page High Quality PDF was 69,242,072 bytes. Export, download and inspection took 15,806 ms |
| Multi-chunk ZIP | 15,175,867 bytes. Export took 713 ms and preview through import took 27,372 ms. The destination space preserved voice metadata and original bytes |
| 25,000,000-byte JPEG | 4,650 ms |
| 100,000,000-byte WAV | 10,152 ms |
| 50,000,000-byte text attachment | 4,600 ms |
| 500,000,000-byte MP4 | 60,257 ms |

The four media timings include upload, processing and digest checks. The scanner had already seen the synthetic files in previous attempts. These numbers do not represent sustained transcoding performance. At the sample point the shared private test directory occupied 1,615,758,891 bytes. The earlier 500 MB pass took 162,132 ms with the same limit and different host load.

A separate Windows run selected RepresentativeWorkload and ExportArchiveReimportsThroughScanAndDerivativePipeline with a fresh scanner and isolated temp root. Both passed with no skips. A PowerShell sampler summed file lengths in the private application directory, excluding SQL exchange, at 120 ms intervals plus enumeration overhead. Across 1,137 observations the highest total was 217,016,190 bytes in 101 files. This excludes SQL, browser scratch, Docker layers and the source fixtures. The test process peak working set at the album checkpoint was 1,406,279,680 bytes, including the downloaded PDF and inspection. The 500-page job queued for 22.7 ms and ran for 8,685.1 ms on one attempt. The 25-page album took 16,215 ms including transfer and inspection. The 15,175,872-byte ZIP took 1,422 ms to export and 25,081 ms from preview through import. Sampling can miss short-lived disk use.

## Verification results

Counts in each cell are passed / failed / skipped. The Windows baseline and release gate ran on 2026-12-24. Totals exclude repeated and diagnostic runs.

| Project | Post-merge Linux run 10 | Windows 79bc8c8 defaults | Windows 67f4faa full | Ubuntu d86d6e5 run 12 |
|---|---:|---:|---:|---:|
| Domain.UnitTests | 16 / 0 / 0 | 16 / 0 / 0 | 16 / 0 / 0 | 16 / 0 / 0 |
| Application.UnitTests | 8 / 0 / 0 | 8 / 0 / 0 | 8 / 0 / 0 | 8 / 0 / 0 |
| ArchitectureTests | 9 / 0 / 0 | 9 / 0 / 0 | 9 / 0 / 0 | 9 / 0 / 0 |
| IntegrationTests | 74 / 1 / 17 | 75 / 0 / 17 | 103 / 0 / 0 | 103 / 0 / 0 |
| **Total** | **107 / 1 / 17** | **108 / 0 / 17** | **136 / 0 / 0** | **136 / 0 / 0** |

[GitHub Actions run 12](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51590941081) succeeded on 2026-12-24. [Job 159455862747](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51590941081/job/159455862747) on Ubuntu 24.04 reported 13 GiB free initially, 27 GiB after cleanup and 18 GiB before testing. Release compilation had zero warnings and errors. The model and package checks, three builds, HEIC decode, scanner, four TRX checks, performance thresholds, PDF inspection and API diff passed. Integration took 6 min 18 s. Two additional crash tests passed in five seconds each. The [backend-evidence artifact](https://github.com/LoaiSaberC4r/OurChapter/actions/runs/51590941081/artifacts/17771033773) contains TRX and measurements with seven-day retention. Its ZIP SHA-256 is `79cb6a0257076b391ae67f45da58b00ceeaa161da570b4349a13a49461e7e0a3`. GitHub warned that the v4 setup, checkout and upload actions targeted Node 20 and ran under Node 24.

The full integration project ran for 11 min 28 s. All four TRX files passed the mandatory result checker. This includes clean and populated upgrades, idempotent script replay, database constraints, full and point-in-time restores, HTTP readiness against disposable SQL and a running Worker, all 15 media containers, contract, permissions, privacy, race, recovery, workload and rendering cases. The scanner health and Worker HEIC decoder were checked separately. All three PDF samples passed external inspection. Runtime regeneration produced no Git diff. Comparing method/path pairs against 79bc8c8 yielded no additions or removals. The 203 operations comprise 196 bearer-protected operations and seven anonymous operations.

On Windows the worker connected and claimed the export at 12:46:50.190 UTC. The unpublished intent at 12:46:52.900 UTC carried 1,438 bytes and a matching digest. Lease expiry was 12:51:50.190 UTC. The child ran under the test fixture's isolated storage root and was killed only after the named SQL lock wait. Its observed exit was −1 with 31 stdout characters and zero stderr characters. Diagnostics record the generated directory basename and timing without copying worker payloads or credentials. Recovery produced one published artifact and one completion notice. The test checked download denial before recovery and compared the final bytes after sweep.

The local NuGet audit found no flagged packages. Platform security, key custody, malware signatures, penetration testing, infrastructure operations and performance under production concurrency require separate validation.

### Repeated recovery and concurrency checks

The Linux check used a Git archive of 67f4faa, the .NET 10 SDK container (10.0.405, three CPUs, 2,400 MiB), Docker Desktop's local engine and a fresh disposable SQL fixture for each invocation. The IntegrationTests Release build completed with zero warnings and errors. From that build the following command ran three times with separate result directories.

```sh
dotnet test tests/OurChapter.IntegrationTests -c Release --no-build --filter FullyQualifiedName~WorkerProcessDeath --logger trx --results-directory "/results/recovery-$i"
```

| Linux run | Claim UTC | Staged UTC | Bytes | Child exit | Passed / failed / skipped |
|---|---|---|---:|---:|---|
| 1 | 12:52:04.610 | 12:52:08.844 | 1,438 | 137 | 1 / 0 / 0 |
| 2 | 12:52:44.301 | 12:52:47.567 | 1,438 | 137 | 1 / 0 / 0 |
| 3 | 12:53:22.393 | 12:53:25.630 | 1,439 | 137 | 1 / 0 / 0 |

All three children connected to SQL, reached the gated write under a live five-minute lease and were terminated by the test. Each captured 30 stdout characters and no stderr. Each archive was compared against its own journal length and digest. These three local Linux process tests were independent of the hosted Ubuntu workflow.

Two additional Windows runs of the IntegrationTests project used Release --no-build with TRX output. The first selected WorkerProcessDeath, HistoryWorkload and TagRace (3 passed). The second selected WorkerProcessDeath, InvitationRacesKeepMembershipConsistent, PartnerWritesAgreeOnFinalVersion, ReuseRevokesTheWholeSession and SourceRefreshCannot (11 passed). Both had zero failures or skips. Including the full run, the crash case passed three times on Windows and three times on Linux. All tests used disposable data.

Without the media boundary cases, the history run reported 293,703,680 bytes of cumulative process peak working set at archive time, 42,980,704 bytes allocated during the archive, 125 commands and 1,079.6 ms. Revocation used 11 commands, 659,712 bytes of allocations and 68.5 ms. The mixed-search P95 was 135.5 ms. This smaller repeat illustrates the influence of previous tests on process peak memory. It does not establish an upper memory bound for production.

## Readiness and handoff

**Backend verification passed for the defined scope on d86d6e5.** The seven required fixes and five additional findings above have regression evidence. No known release-blocking backend defect remains in those checks. The two new migrations require separate review and controlled application. The backend is ready for owner review for frontend integration. The branch has not been merged or deployed.

Of the 177 business rows, 174 are Verified for their demonstrated backend scope. REQ-M19-008, REQ-M22-001 and REQ-M22-002 remain Implemented because organizational handling of content, whole-site translation and visual layout require separate evidence. Of the 15 NFRs, 14 are Verified within their stated limits and NFR-12 remains Deferred to the client. The [integration guide](../api/Frontend-Integration.md) covers sequences, retries and error handling. Clients should reload state on a 409 for an ambiguous legacy book or print receipt.

| Separate acceptance | Evidence still needed |
|---|---|
| Client | Owner approval before UI/UX or frontend implementation. Test separate partner journeys, playback, consent, reconnects, browser layout, language switching, accessibility and editor-to-PDF comparisons. |
| Physical output | Review real prints for color, font fidelity and dimensions. Scan printed codes on target devices and complete authenticated navigation. |
| Providers | Validate SMTP and Web Push credentials, deliverability, endpoints and operational handling in an approved environment. |
| Rights and privacy | Confirm artwork and uploaded content rights, disclosures, retention, organizational use and jurisdictional obligations with the appropriate owners. |
| Production | Validate TLS, encryption and key custody, the shared private filesystem and atomic promotion, malware signature updates, migration rollout, restoration controls, live monitoring, alerting and sustained capacity. Benchmark long tag transactions and concurrent media jobs against the intended deployment. |

### Proposed CMP-DOC-09 update

Keep the original unchanged pending owner review. Proposed entry for 2026-12-24 follows.

> OC-MASTER-004 completed backend verification for Phase 18 on branch codex/oc-master-004-backend-finalization, candidate d86d6e5. Windows and GitHub Actions run 12 each passed 136 tests with zero failures and zero skips. The backend preserves 203 REST operations across 22 modules. Two forward migrations await deployment review. Next milestone is UI/UX and frontend integration after owner approval. Physical output, live providers, rights, operational capacity and production release remain separate acceptance gates.
