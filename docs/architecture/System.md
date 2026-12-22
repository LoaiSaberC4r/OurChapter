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
- Ordinary content deletion gives 30 days to recover. A full-space request instead requires joint consent and has no scheduled purge. Two distinct members can approve early removal. A privacy request or account deletion freezes the shared space pending review and takes precedence over ordinary recovery. A hold can block scheduled deletion.
- Publications have queued, ready or revoked status. Job failure and expiration are reflected on reads. QR codes point to platform IDs. Neither an export UUID nor QR possession bypasses access checks.

## Job execution

Domain changes, outbox records and scheduled jobs use the same DbContext. A conditional SQL update takes a ten-minute lease. Handlers have an eight-minute cancellation deadline. A rowversion protects completion. A restart reclaims expired leases. Exceptions back off exponentially and stop after five recorded failures. Retry needs jobs.retry. There is no exactly-once SMTP guarantee. The legacy email dispatcher has a separate configurable lease, status and retry counter. Corrections should retain atomic request writes and idempotent consumer behavior.

The worker copies authorized objects to ZIP entries and embeds a manifest. It loads a single saved design for a PDF, escapes text, allows known CSS values, QR data images and intercepted private image requests, and runs Chromium offline with JavaScript disabled. Very large documents require further memory work. The local workload rendered a 500-page text PDF. Large image-heavy publications still need stress testing.

## Metrics

Relationship days equal the account-local calendar date minus the space start date, or null without a start date. Special date count includes each populated milestone field. Rediscovery matches exact calendar month and day, including February 29 only in leap years. Reminders check today and the previous local day. Memory and book counts exclude ordinary deletions. Photo count is the number of distinct ready shared photo assets, including the couple photo. Locations count distinct nonempty stored strings under database collation. Year summaries use the memory date. No relationship score or recommendation is inferred. Admin storage totals sum declared asset sizes, so they are not physical disk usage. OpenTelemetry instruments ASP.NET requests and the OurChapter activity source and meter. jobs.processed is tagged by outcome. Configure an exporter separately for collection.
