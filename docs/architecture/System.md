# System and domain model

OurChapter is one .NET 10 application with two processes. The REST host resolves authenticated user, session and space, applies policies, then invokes an application slice or account/provider contract. Infrastructure persists the result. The worker consumes the same SQL database and private volume. API reads re-evaluate authorization. Clients reconcile lost live hints from book revisions.

## Boundaries

Domain references only the base class library. Application references Domain and uses FluentValidation and the EF Core package to express asynchronous queries over IStore. SQL Server, Identity, mail, Chromium, QR encoding and filesystem adapters are confined to Infrastructure. API and Worker reference Application and Infrastructure. The ASP.NET host owns routes, transient live subscriptions, localization, rate partitions, status codes and correlation. Identity provider calls and some account and admin orchestration remain in Infrastructure. This is a provider-coupling trade-off.

The master task replaces the prior BuildingBlock dependency graph. The original library remains independently accessible. The product does not import MediatR, a generic repository, an external broker or a distributed cache.

## Aggregates and transitions

- A user can have many revocable sessions. Refresh tokens belong to one session. A challenge is bound to a purpose, account and destination and expires. Security events use identifiers and action names.
- A pending Space has one Member. Joining fills slot two and activates the space in the same commit. Invitation transitions are pending to accepted, cancelled or rejected. Expiry is evaluated at use. There is no partner replacement, separation, or owner privilege.
- An Asset belongs to an uploader and optionally a space. Personal, staged and capsule uploads initially have no space. An upload accumulates ordered chunks, enters processing at its expected length and becomes ready only after validation and scanning. Creation of a space promotes its staged cover. Other shared uploads require existing membership.
- A Memory owns distinct photo and category associations. The primary references an authorized photo. Tags, locations, links and optional multimedia stay on the canonical memory. Category hiding preserves links.
- Automatic books query memories. Custom books have immutable revision snapshots of ordered canvas pages. Duplicating or importing references existing media. Edits, undo, redo, finalization and reopening compete on the same version. Only the current editor's head can be undone. Clients resubmit an operation UUID for deduplication.
- A capsule has one author and targets the other partner or both members. The sealed schedule cannot be changed. Dedicated capsule media is excluded from shared lists and packages. Existing memory and book references have separate access rules.
- Ordinary content deletion gives 30 days to recover. Two distinct members can approve early removal. A full-space request requires joint consent, then immediate restriction and a guarded erasure job after 30 days. A privacy request or account deletion restricts the space and takes precedence over ordinary recovery. See [D16–D27](../business/Decisions.md).
- Publications have queued, ready or revoked status. Job failure and expiration are reflected on reads. QR codes point to platform IDs. Neither an export UUID nor QR possession bypasses access checks.

## Read models and collaboration

SQL Server maintains normalized search keys at write time. Memory title, location and body use a trigger because the optimizer expanded the computed expressions during ranking. Category, book, media and capsule metadata use persisted computed columns. A separate trigger projects only current chapter and visible text/date fields from the book snapshot into books.SearchLines. Search joins those lines to the active book, space and member. The single-page reader still uses parameterized OPENJSON. SearchMaintenance refreshes current values under a live administrative grant in batches of 100 memories or categories and eight books. SQL Server full-text services remain optional.

Tag changes page by memory ID. Each group of up to 100 associations flushes inside the same serializable transaction and releases tracked memory, link and audit state. A failed bulk or import item rolls back its SQL savepoint before writing the independent failure result. See [ADR 002](../adr/002-Command-and-query-boundaries.md).

The API stores each connection locally and leases presence in SQL. Each host follows committed audit changes and book revisions, validates its own subscribers and expires stale registrations. Reconnection uses the latest committed memory or a revision cursor. Delivery can repeat. Treat a hint as a reason to reload through the authorized resource endpoint.

## Job execution

Application slices use IObjects. Hosts bind it to the same IPrivateVolume used for readiness, codecs, staging, recovery and backups. Replacements must offer a private mounted filesystem, random access and atomic same-volume promotion. A remote blob store would need a compatible staging adapter. Archives iterate 128 memories, four books or revisions and 64 asset descriptors at a time. Each book captures a revision ceiling. File bytes stream with one 128 KiB buffer. Scoped reference sets, the manifest and ZIP directory still scale with entry count.

Domain changes, outbox records and scheduled jobs use the same DbContext. JobPump uses a conditional SQL claim and per-kind concurrency limits. See JobPolicies for lease length, renewal, timeout, attempts and backoff. A separate scope renews long leases. Completion checks the current lease and rowversion. A restart reclaims expired work. Bulk and import items commit independently with their outcomes. The artifact journal records target, staging ID, length and digest before promotion. The worker checks the publication boundary again before committing. Retry needs jobs.retry. There is no exactly-once SMTP guarantee. The legacy email dispatcher has a separate configurable lease, status and retry counter. Corrections should retain atomic request writes and idempotent consumer behavior.

The worker copies authorized objects to ZIP entries and embeds a manifest. It loads a single saved design for a PDF, escapes text, allows known CSS values, QR data images and intercepted private image requests, and runs Chromium offline with JavaScript disabled. PrintRenderer keeps canvases intact and starts a new browser context after 32 pages, before exceeding an estimated 48 million decoded image pixels across pages, or after 2 million HTML characters. One complex canvas can exceed those batch budgets. PdfPig copies the printed pages and annotations to a private staging stream. An unreadable image or a page count mismatch prevents publication.

## Metrics

Relationship days equal the account-local calendar date minus the space start date, or null without a start date. Special date count includes each populated milestone field. Rediscovery matches exact calendar month and day, including February 29 only in leap years. Reminders start with today and the previous local day. A stored checkpoint processes missed dates in windows of up to 31 local days per pass. Memory and book counts exclude ordinary deletions. Photo count is the number of distinct ready shared photo assets, including the couple photo. Locations count distinct nonempty stored strings under database collation. Year summaries use the memory date. No relationship score or recommendation is inferred. Admin storage totals sum declared asset sizes, so they are not physical disk usage. OpenTelemetry instruments ASP.NET requests and the OurChapter activity source and meter. jobs.processed is tagged by outcome. Configure an exporter separately for collection.
