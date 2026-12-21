# ADR 001 — Product boundaries and persistence

Status is implemented for development, pending product and production review.

The Phase 0 template coupled every product project to reusable BuildingBlock projects. The requested graph takes precedence. Keep the existing .sln format and five physical products. Retain the standalone library outside the graph and preserve the initial migration. Do not register its optional no-op malware provider.

Use a small typed dispatcher for commands and queries with FluentValidation and scoped feature handlers for other use cases. This avoids bringing a separate mediator dependency and its licensing decision into the product. IStore exposes typed EF sets for LINQ projection and transactional persistence. This couples Application to EF query semantics, but avoids a repository per model. SQL-specific providers, migrations and Identity stay outside Domain and Application.

Wasla's local checkout at 612f924 informed explicit JWT validation, security challenges with attempt and expiry checks, protected delivery payloads, transaction boundaries and lease-based dispatch. None of its healthcare entities, configuration secrets or customer identifiers were imported.

Use SQL jobs with leases, rowversion and a unique target/kind key. Do not require a message broker. Events sent via SignalR after persistence are advisory. A crash between commit and notification is recoverable by querying the latest book and its history. Presence is local to a process.

The print experiment checked bidirectional text, a rotated bounding box and a PDF font resource. Based on that evidence the development worker uses headless Chromium via Playwright. Treat this as provisional until font licensing, sandbox availability, visual fidelity, quality and large-document performance are established. Export lifetime of 24 hours and storage caps are reversible engineering choices. They are not approved business limits.
