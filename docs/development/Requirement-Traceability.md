# OC-MASTER-003 requirement traceability

See the [schema](../database/Schema.md) for persistence and the [HTTP operation table](../api/Operations.md) for entry points and authorization by module. The business rows retain the CMP-DOC-02 and CMP-DOC-03 v1.0 identifiers and rules. The baseline is ae395fc1. Each row inherits the module's code, evidence and applicable [decisions](../business/Decisions.md). [OC-MASTER-003](OC-MASTER-003.md) maps advanced groups to persistence, entry points, authorization and verification. The initial gaps below describe the earlier review.

Verified identifies directly exercised backend behavior. Implemented identifies code and reviewed contracts with narrower direct coverage. Partial means a material capability or its validation still falls short. Deferred is outside the backend assignment. Client interaction, physical print and production services are never inferred from backend results.

## M01 Accounts

- Existing implementation in Accounts/Accounts, Sessions, AccountRoutes covers Challenges, rotation and enrollment.
- Initial gap — Disable missing, successful TOTP and challenge races untested.
- Rules — RULE-M01-001, RULE-M01-002, RULE-M01-003, RULE-M01-004, RULE-M01-005, RULE-M01-006, RULE-M01-007.
- Test locations — Flows, AccountFlow, MembershipFlow, NoticeFlow, ExplorerFlow.
- Validation — Serializable credential writes, TOTP disable and recovery-code lifecycle. SQL HTTP tests cover expiry, replacement, bad codes, cooldown, refresh reuse, suspension and password races.
- OC-MASTER-003 — Sessions, ProtectedTokens and Erasure implement D16, D19 and D20. AccountFlow exercises recovery and protected storage. AdvancedFlow checks identity retirement. Publication tests cover private exports.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M01-001 | RULE-M01-001, RULE-M01-002 | Support personal registration, login, logout, email verification, password recovery and password changes. | Verified |
| REQ-M01-002 | RULE-M01-002 | Provide personal profile management and account security settings. | Verified |
| REQ-M01-003 | RULE-M01-004 | Support two-factor authentication, login history, device/session management and session revocation. | Verified |
| REQ-M01-004 | RULE-M01-003, RULE-M01-007 | Require a verified email matching the invitation before accepting it. Existing users log in; new users register and verify before acceptance. | Verified |
| REQ-M01-005 | RULE-M01-005 | Permit a user to request deletion of their own account and export their authorized personal data without requiring partner consent. | Verified |
| REQ-M01-006 | RULE-M01-006 | Permit independent language, notification and account preferences. | Verified |

## M02 Couple space

- Existing implementation in Library/Couples, Invitation, Membership covers Slot and user uniqueness, pending invitations.
- Initial gap — Deletion and invitation races, delivery link.
- Rules — RULE-M02-001, RULE-M02-002, RULE-M02-003, RULE-M02-004, RULE-M02-005, RULE-M02-006, RULE-M02-007, RULE-M02-008, RULE-M02-009, RULE-M02-010, RULE-M02-011, RULE-M02-012, RULE-M02-013.
- Test locations — LibraryFlow, RulesTests, MembershipFlow, LibraryTests, MembershipRaces.
- Validation — Serializable create, respond and cancel recheck membership. One create and one accept win in races. Replacement invalidates old invitation. Tests also cover pending authoring, cancellation, rejection and independent deletion after joining. SQL races cover cancel, resend, expiration and either participant requesting erasure during acceptance.
- OC-MASTER-003 — MembershipFlow verifies restrictions for independent deletion and both approvals, advances the scheduled worker and checks removal of memories and assets. Invitation races use SQL.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M02-001 | RULE-M02-001, RULE-M02-007 | A registered user can create a private Couple Space or join a space through an eligible invitation. A user may belong to at most one space. | Verified |
| REQ-M02-002 | RULE-M02-002, RULE-M02-003 | Provide Pending (one creator) and Active (two partners) membership states. The pending creator may personalize the space and add memories before acceptance. | Verified |
| REQ-M02-003 | RULE-M02-004 | Invite the partner by email and single-use invitation link; invitation expires after 72 hours and is bound to the invited email. | Verified |
| REQ-M02-004 | RULE-M02-005, RULE-M02-006 | Allow only one active pending invitation per space; support cancellation, rejection and resend, with resend invalidating the old invitation. | Verified |
| REQ-M02-005 | RULE-M02-007, RULE-M02-008, RULE-M02-013 | Prevent admission of a third member, joining multiple spaces, reuse of consumed invitations and unauthorized acceptance. | Verified |
| REQ-M02-006 | RULE-M02-009, RULE-M02-010 | Provide equal permissions to both partners irrespective of which created the space. Record actor identity for additions, edits and deletions. | Verified |
| REQ-M02-007 | RULE-M02-011 | Provide joint approval for ordinary full-space deletion; personal account deletion and legitimate privacy-removal rights remain independent. | Verified |
| REQ-M02-008 | RULE-M02-012 | On personal account deletion, stop new shared operations and handle remaining content according to privacy policy; do not automatically erase the other partner's data. | Verified |

## M03 Personalization

- Existing implementation in Space, Couples, Housekeeping covers Single date and story.
- Initial gap — Mandatory start, missing milestones and catch-up.
- Rules — RULE-M03-001, RULE-M03-002, RULE-M03-003, RULE-M03-004, RULE-M03-005.
- Test locations — LibraryFlow, Benchmark, MembershipFlow, ExplorerFlow.
- Validation — Optional start, milestones, color and nullable duration. Partner write conflict returns 409. UTC and Riyadh catch-up tests run across a leap-day boundary. Both partners read back the story, theme, color, start date and three milestones.
- OC-MASTER-003 — Reminders persists a per-user local-date checkpoint. MembershipFlow and NoticeFlow exercise leap dates, local calendar changes and missing start dates.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M03-001 | RULE-M03-001 | Require a Couple Space name and couple photo. | Verified |
| REQ-M03-002 | RULE-M03-002 | Support optional relationship start date, engagement date, wedding date and Our Story description. | Verified |
| REQ-M03-003 | RULE-M03-002 | Support optional shared themes and colors. | Verified |
| REQ-M03-004 | RULE-M03-003 | Display relationship-duration counter when a start date is available. | Verified |
| REQ-M03-005 | RULE-M03-004, RULE-M03-005 | Display recorded special dates and allow their management by either partner; integrate reminders with M17. | Verified |
| REQ-M03-006 | RULE-M03-004 | Both partners have equal rights to update shared personalization. | Verified |

## M04 Categories

- Existing implementation in Category, Library/Memories, Recovery covers Catalog copies, hide and rename.
- Initial gap — Reset, replacement and fallback missing.
- Rules — RULE-M04-001, RULE-M04-002, RULE-M04-003, RULE-M04-004, RULE-M04-005, RULE-M04-006, RULE-M04-007, RULE-M04-008, RULE-M04-009.
- Test locations — CategoryFlow, DependencyFlow, ExplorerFlow.
- Validation — Independent settings, reset, representative fallback, alternative assignment and restore. Assignment versus deletion exercised. Updating a published bilingual default affects a new space only. A customization and reset retain the first space's labels, style and visibility.
- OC-MASTER-003 — CatalogArtwork and Category.Copy validate and snapshot approved artwork. ExplorerFlow covers invalid content and independent copies. Legacy defaults with unknown provenance remain custom.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M04-001 | RULE-M04-001, RULE-M04-002 | Provide default categories and user-created custom categories; categories are single-level only. | Verified |
| REQ-M04-002 | RULE-M04-002, RULE-M04-003 | On space creation, create an independent set of default categories; catalog changes affect new spaces rather than automatically overriding existing spaces. | Verified |
| REQ-M04-003 | RULE-M04-005 | Support category name, description, representative image, icon, color and display order. Every category has a representative image. | Verified |
| REQ-M04-004 | RULE-M04-004 | Allow both default and custom categories to be renamed, reordered, hidden, deleted and customized. Default categories additionally support restoration of default settings. | Verified |
| REQ-M04-005 | RULE-M04-005, RULE-M04-006 | Category image may come from a default image, media library, existing memory photo or new upload. Do not require an extra upload. On permanent removal of its selected image, use a default fallback. | Verified |
| REQ-M04-006 | RULE-M04-007 | Allow one memory to belong to several categories, retaining one canonical memory. | Verified |
| REQ-M04-007 | RULE-M04-008, RULE-M04-009 | Category deletion never deletes its memories. Require reassignment for memories that would otherwise have no category. | Verified |

## M05 Memories

- Existing implementation in Memory, Library/Memories covers Canonical record, joins and primary key.
- Initial gap — Excess photo cap and edit audit gaps.
- Rules — RULE-M05-001, RULE-M05-002, RULE-M05-003, RULE-M05-004, RULE-M05-005, RULE-M05-006, RULE-M05-007, RULE-M05-008, RULE-M05-009, RULE-M05-010, RULE-M05-011, RULE-M05-012.
- Test locations — MemoryLimits, LibraryFlow, CategoryFlow, MembershipRaces, NoticeFlow, ExplorerFlow.
- Validation — 100-photo limit, persisted position and actor metadata. Tests exercise primary replacement, invalid edits and canonical reads. Concurrent edit, deletion, restoration and competing partner writes preserve the winning version. Creator, editor, dates, links and cross-partner edits are checked across views.
- OC-MASTER-003 — Bulk, TagManager and MediaInsights share MemoryContent validation. SharedMultimediaSurvivesStudioAndAuthorizedPrint exercises optional fields and four scanned extras. AdvancedFlow checks mixed outcomes, tags, duplicates, withdrawal and tenant isolation.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M05-001 | RULE-M05-001 | Either partner may create, view, edit and ordinarily delete memories within their own space. | Verified |
| REQ-M05-002 | RULE-M05-002 | Require title, memory occurrence date, at least one valid photo and at least one category. | Verified |
| REQ-M05-003 | RULE-M05-003 | Support optional description, location, videos, audio tracks, voice recordings, external media links, attachments and tags. | Verified |
| REQ-M05-004 | RULE-M05-004, RULE-M05-005 | Use the only uploaded photo automatically as primary. With multiple photos, require the user to select the primary photo from the attached photos. No separate Memory cover photo upload. | Verified |
| REQ-M05-005 | RULE-M05-004, RULE-M05-006, RULE-M05-007 | Allow changes to primary photo and photo order; exactly one primary photo per memory. Ordinary removal of a primary photo requires a replacement; removal of the final photo is prohibited in ordinary editing. | Verified |
| REQ-M05-006 | RULE-M05-009 | Allow multiple category assignments, with edits reflected in each category and removal of a category association not deleting the memory. | Verified |
| REQ-M05-007 | RULE-M05-010 | Record creator, creation time, last editor and update time. Distinguish occurrence date from upload/creation date. | Verified |
| REQ-M05-008 | RULE-M05-001, RULE-M05-009 | Integrate multimedia playback, interaction, personal/shared favorites, activity history, search and recovery. | Verified |
| REQ-M05-009 | RULE-M05-011 | Allow a memory and its existing media to be used in multiple books without unnecessary duplication. | Verified |
| REQ-M05-010 | RULE-M05-008, RULE-M05-012 | Enforce approved initial media limits, access control and dependency-safe removal. Privacy-required removal overrides ordinary last-photo restrictions; affected content may need to be hidden or removed. | Verified |

## M06 Media

- Existing implementation in Library/Assets, Processor, PrivateStorage covers Chunks, scan and previews.
- Initial gap — Incomplete formats, derivatives and cleanup.
- Rules — RULE-M06-001, RULE-M06-002, RULE-M06-003, RULE-M06-004, RULE-M06-005, RULE-M06-006, RULE-M06-007, RULE-M06-008, RULE-M06-009, RULE-M06-010, RULE-M06-011, RULE-M06-012, RULE-M06-013.
- Test locations — FormatFlow, DependencyFlow, Experiments, WorkerRaces, CapsuleFlow, DownloadRaces.
- Validation — All 15 sample types, original comparison, playback ranges, cancellation, duplicate reuse and reconciliation check. Two simultaneous completion requests share a single processing job. New tests cover missing chunks, overlapping duplicate uploads, post-decode holds and 1,800 versus 1,801 seconds of PCM voice. Cancellation or a newly restricted space during upload leaves no committed chunk or media job.
- OC-MASTER-003 — Inspection, Processor, Derivatives and StorageMaintenance handle metadata, hashing, previews, original bytes and repair. FormatFlow covers the 15 fixtures. DependencyFlow checks original bytes, the QR destination and a historical book association before and after restore and confirms layout placeholders after permanent removal. ProcessRecovery interrupts a real worker after journaling an export.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M06-001 | RULE-M06-001 | Provide a shared library of photos, videos, audio, voice recordings and attachments. | Verified |
| REQ-M06-002 | RULE-M06-002 | Support multi-file upload, drag and drop, visible progress, resumable uploads and recording of voice media. | Verified |
| REQ-M06-003 | RULE-M06-003, RULE-M06-013 | Preserve original files and quality; generate optimized previews/thumbnails and browser-compatible representations where necessary. Allow authorized original downloads. | Verified |
| REQ-M06-004 | RULE-M06-004 | Extract available metadata such as photo capture date; do not require metadata to create a memory. | Verified |
| REQ-M06-005 | RULE-M06-005 | Detect duplicate media and enable reuse across memories, books and category images without unnecessary original-file storage duplication. Do not expose cross-space duplicate information. | Verified |
| REQ-M06-006 | RULE-M06-006, RULE-M06-013 | Validate file types, content and operational limits; authorize every private media access. | Verified |
| REQ-M06-007 | RULE-M06-007 | Distinguish removing an association from deleting the library asset. Removing from a book or memory does not automatically delete the original asset. | Verified |
| REQ-M06-008 | RULE-M06-008, RULE-M06-011 | Show affected references before deleting a used asset. Respect last-photo and category-image rules, recovery and legitimate privacy-removal rights. | Verified |
| REQ-M06-009 | RULE-M06-009, RULE-M06-010 | Restore deleted assets and valid associations under M18. Permanently removed book assets are represented by placeholders, preserving page layout. | Verified |
| REQ-M06-010 | RULE-M06-003, RULE-M06-012 | Support scalable browsing, pagination and optimized display for large libraries. No standalone photo/video editor in the initial release. | Verified |

## M07 Explorer

- Existing implementation in Explore, Memories, LibraryModel covers Paged views.
- Initial gap — Visibility, tag and ordering coverage.
- Rules — RULE-M07-001, RULE-M07-002, RULE-M07-003, RULE-M07-004, RULE-M07-005, RULE-M07-006.
- Test locations — CategoryFlow, Benchmark, ExplorerFlow.
- Validation — Creator, sort, favorites and hidden category handling. SQL plan captured for paged gallery. Combined creator, category, date, tag, location and text filters, favorites, hidden categories and chronological pagination cover one canonical memory.
- OC-MASTER-003 — Explore and SqlSearch project current eligible rows. ExplorerFlow, AdvancedFlow and Benchmark cover navigation, category and tag filters, language handling and isolation.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M07-001 | RULE-M07-001 | Gallery View displays memory cards using their primary photos. | Verified |
| REQ-M07-002 | RULE-M07-001 | Timeline View displays memories chronologically by occurrence date. | Verified |
| REQ-M07-003 | RULE-M07-002 | Category View browses default/custom categories and their associated memories. | Verified |
| REQ-M07-004 | RULE-M07-002 | Book View supports interactive page-based reading of memories, integrated with the automatic book. | Verified |
| REQ-M07-005 | RULE-M07-004 | Support search/filtering by title, description, date range, categories, location, tags and creator. | Verified |
| REQ-M07-006 | RULE-M07-006 | Open memory details, multimedia and interaction from applicable views. Support favorite memories as an additional retrieval path. | Verified |
| REQ-M07-007 | RULE-M07-003, RULE-M07-005 | Do not duplicate underlying content across views; hide deleted or unauthorized content from ordinary browsing. | Verified |

## M08 Books

- Existing implementation in Book, Studio, Layouts covers Import and revision snapshots.
- Initial gap — Explicit merge, history reuse and page limit.
- Rules — RULE-M08-001, RULE-M08-002, RULE-M08-003, RULE-M08-004, RULE-M08-005, RULE-M08-006, RULE-M08-007, RULE-M08-008, RULE-M08-009, RULE-M08-010, RULE-M08-011.
- Test locations — StudioWorkflow, CanvasTests, BookRaces, RealtimeFlow, ExplorerFlow.
- Validation — Copied fields and selected source refresh, reopen, restore, selected earlier PDF and independent snapshots exercised. Book records include language metadata and activity times. Concurrent source writes reject stale refreshes. Replaying a successful refresh returns the saved receipt. The automatic book reflects live edits, deletion and restoration in date order.
- OC-MASTER-003 — Generation, Composer and Compare use the existing Canvas and Book revision history. AdvancedFlow verifies proposals, stale inputs and replay. StudioWorkflow adds a book-only dedication, a chapter, a cover, reordered pages and deletion via a partner edit. Book tests check explicit refresh and historical publication.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M08-001 | RULE-M08-001 | Provide an Automatic Memory Book that reflects current memories in chronological order and updates on additions, edits and deletions. | Verified |
| REQ-M08-002 | RULE-M08-002 | Provide Our Library, listing the couple's custom books and access to the automatic book. Multiple custom books are supported. | Verified |
| REQ-M08-003 | RULE-M08-003, RULE-M08-006 | Support book name, description, cover design/photo, dedication, theme, page size/orientation, optional chapters, pages, soundtrack, language, status and audit timestamps. | Verified |
| REQ-M08-004 | RULE-M08-004 | Provide Quick Book for selecting memories, choosing templates/themes, automatic page layout, arranging pages, preview and PDF export. | Verified |
| REQ-M08-005 | RULE-M08-005 | Provide Creative Studio (M09) for detailed free-canvas creation and editing. | Verified |
| REQ-M08-006 | RULE-M08-005 | Support adding, removing and reordering pages and chapters, and adding book-specific pages such as dedications or letters without creating a memory. Photo-first rules for memories do not require photos on every book page. | Verified |
| REQ-M08-007 | RULE-M08-006, RULE-M08-009 | Reuse existing photos, recordings and other media; cover photos can be selected from existing media or uploaded specifically for the book. This is distinct from the prohibited separate Memory cover requirement. | Verified |
| REQ-M08-008 | RULE-M08-007, RULE-M08-008 | Custom books preserve their independent layout and copied descriptive content when the source memory is edited. Offer explicit Update from Original Memory with preview. Source media references remain subject to privacy and deletion. | Verified |
| REQ-M08-009 | RULE-M08-011 | Support draft, finalization, reopen as new revision, previous version preview/export, duplicate book, recovery and full-screen reading. | Verified |
| REQ-M08-010 | RULE-M08-009, RULE-M08-010 | Removing a book does not delete source memories or assets. Books and their revisions remain private. | Verified |

## M09 Studio

- Existing implementation in Canvas, Studio, BookRoutes, BookPages, BookPageReader covers Versioned canvas.
- Initial gap — Rendered preview and concurrent undo.
- Rules — RULE-M09-001, RULE-M09-002, RULE-M09-003, RULE-M09-004, RULE-M09-005, RULE-M09-006, RULE-M09-007, RULE-M09-008, RULE-M09-009.
- Test locations — CanvasTests, StudioWorkflow, Benchmark, BookRaces, AdminFlow, RealtimeFlow.
- Validation — Rendered page and size preview, style metadata, author-aware undo and redo and 500-page serialization and render. Persisted multi-step redo, partner edits, template retirement and reconnect are exercised. SQL projects one requested canvas and the service filters unavailable assets.
- OC-MASTER-003 — Canvas, Studio and Layouts validate identities and geometry. StudioWorkflow and AdvancedFlow round-trip saved layers, transformed copies of an ornament, a frame, a shape, a date, bilingual alignment, audiovisual elements, QR and a hidden note across partner edits. AdminFlow covers retired templates and palettes. Benchmark reads the last page and composes a 100-memory proposal. The opt-in photo workload exercises the same proposal and high-quality export services with distinct multi-megapixel sources.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M09-001 | RULE-M09-001 | Each page supports a free canvas, not merely predefined form slots. Users can design from scratch or start from a template. | Verified |
| REQ-M09-002 | RULE-M09-002 | Support dragging, moving, resizing, rotating, duplicating, removing, aligning and layering design elements, including bring-to-front/send-to-back. | Verified |
| REQ-M09-003 | RULE-M09-003 | Support photo, text, shapes, frames, stickers, decorations, backgrounds, dates, audio, voice, video, hidden notes and QR elements. | Verified |
| REQ-M09-004 | RULE-M09-004 | Provide customizable typography, text formatting, colors and backgrounds, with Arabic, English and mixed-language text. | Verified |
| REQ-M09-005 | RULE-M09-005 | Support page templates, themes, automatic layouts and individual page customization. | Verified |
| REQ-M09-006 | RULE-M09-006 | Provide undo/redo, auto-save, preview, collaborative editing, presence and conflict protection. | Verified |
| REQ-M09-007 | RULE-M09-007 | Allow selection and reuse of memory content and existing media without modifying the original memory or original image files. Canvas transformations are not a standalone photo editor. | Verified |
| REQ-M09-008 | RULE-M09-009 | Support page management, book revisions and rendering for the online reader and PDF export. | Verified |
| REQ-M09-009 | RULE-M09-008 | Existing books must not break if an administrative template, theme or catalog asset becomes unavailable for new use; privacy and legal removal still take precedence. | Verified |

## M10 Multimedia

- Existing implementation in Canvas, PrintRenderer covers Playback metadata.
- Initial gap — Playback contract and static fallback gaps.
- Rules — RULE-M10-001, RULE-M10-002, RULE-M10-003, RULE-M10-004, RULE-M10-005, RULE-M10-006, RULE-M10-007, RULE-M10-008, RULE-M10-009, RULE-M10-010, RULE-M10-011.
- Test locations — CanvasTests, FormatFlow, StudioWorkflow, CapsuleFlow.
- Validation — Playback policy endpoint, flip transition, thumbnails, playback derivatives and print fallbacks. Voice isolation verified through a sealed capsule and two restarted hosts.
- OC-MASTER-003 — SharedMultimediaSurvivesStudioAndAuthorizedPrint checks stored audio controls, video, page audio, soundtrack, voice, animated sticker, layers and print fallbacks. Canvas and BookRoutes describe gesture, volume, loop, exclusivity and transitions. MediaRights exposes the external video and copyright policy in both playback and publication status. External URLs remain links and cannot be used as uploaded audio. FormatFlow reads playback ranges. PrintRenderer emits static fallbacks. The player is client scope.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M10-001 | RULE-M10-001 | Memories may have multiple optional audio tracks, voice recordings and video/media links. Support authorized uploaded audio, recorded voice and permitted direct audio URLs. | Verified |
| REQ-M10-002 | RULE-M10-002 | Provide a speaker/headphone icon that plays or pauses audio on user interaction; support volume control and loop. | Verified |
| REQ-M10-003 | RULE-M10-003 | In Creative Studio, allow one or more audio elements on a page with configurable position, size, appearance and color. | Verified |
| REQ-M10-004 | RULE-M10-004 | Support page-specific audio and a book-wide soundtrack. The soundtrack can continue across pages; page audio takes priority. | Verified |
| REQ-M10-005 | RULE-M10-005, RULE-M10-006, RULE-M10-007 | Stop or pause the previous track when another track is selected; do not play multiple conflicting audio tracks simultaneously. Pause the soundtrack while page audio plays; resume the prior soundtrack when page audio ends if it was active. Stop previous page audio when changing pages and book audio on closing. | Verified |
| REQ-M10-006 | RULE-M10-002, RULE-M10-010 | Require user interaction for initial playback where required by browser restrictions; do not force audio autoplay. | Verified |
| REQ-M10-007 | RULE-M10-008 | Reuse existing memory audio in books or select different book/page audio without altering the source memory. | Verified |
| REQ-M10-008 | RULE-M10-009 | Support video thumbnails, inline video playback, interactive page flipping, page transitions (e.g. flip, slide, fade), basic element animations, animated stickers and interactive hidden notes. | Verified |
| REQ-M10-009 | RULE-M10-010 | Honor provider terms and media rights. YouTube may be used only through compliant video playback; no audio extraction or hidden video player to provide audio-only playback. | Implemented |
| REQ-M10-010 | RULE-M10-011 | Represent suitable dynamic content in PDF via links or QR codes; preserve static layout rather than promising live playback inside PDF. | Verified |

## M11 Collaboration

- Existing implementation in Interactions, BookHub covers Book subscriptions and revisions.
- Initial gap — Memory updates, reconnect and revocation.
- Rules — RULE-M11-001, RULE-M11-002, RULE-M11-003, RULE-M11-004, RULE-M11-005, RULE-M11-006, RULE-M11-007, RULE-M11-008.
- Test locations — LibraryFlow, DependencyFlow, StudioWorkflow, RealtimeFlow, NoticeFlow.
- Validation — Memory subscription checks, shared audit feed and author conflicts. Book and memory handshake tests across tenants. Two sockets switch resources, receive committed edits, deduplicate replays and catch up after reconnect. Logout, suspension, membership removal and privacy holds stop updates.
- OC-MASTER-003 — BookHub and PresenceMonitor use SQL presence and committed events. RealtimeFlow exercises two hosts, reconnect, revocation and competing writes. NoticeFlow covers opt-out and aggregation.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M11-001 | RULE-M11-001 | Support comments and replies on memories within the couple space. | Verified |
| REQ-M11-002 | RULE-M11-002 | Support emoji reactions to memories, personal favorites and shared favorites. Personal preferences remain individual; shared favorites are managed by both partners. | Verified |
| REQ-M11-003 | RULE-M11-003 | Record and expose authorized activity history indicating who added, edited or deleted shared content. | Verified |
| REQ-M11-004 | RULE-M11-004 | Provide real-time updates of shared memory and book changes to the other partner. | Verified |
| REQ-M11-005 | RULE-M11-005 | Both partners can open and collaboratively edit the same book; provide editing presence and synchronized changes. | Verified |
| REQ-M11-006 | RULE-M11-006 | Protect against lost updates, conflicting changes and stale edits. Auto-save must not silently overwrite the other partner's work. | Verified |
| REQ-M11-007 | RULE-M11-007 | Integrate relevant interactions with notification preferences and aggregate frequent updates to avoid notification overload. | Verified |
| REQ-M11-008 | RULE-M11-008 | Keep all collaboration private; no public interaction, followers, third-party participants or general chat application. | Verified |

## M12 PDF

- Existing implementation in Publishing, PrintRenderer, ExportJob covers Background Chromium render.
- Initial gap — DPI, selected revisions and output inspection.
- Rules — RULE-M12-001, RULE-M12-002, RULE-M12-003, RULE-M12-004, RULE-M12-005, RULE-M12-006, RULE-M12-007, RULE-M12-008, RULE-M12-009, RULE-M12-010, RULE-M12-011.
- Test locations — StudioWorkflow, Experiments, Benchmark, scripts/inspect-print.py, BookRaces, WorkerRaces.
- Validation — Selected prior revision, page numbers, size preview, link, image and font inspection, QR decode, text-only 500-page PDF. Full-size JPEG derivatives are generated for new HEIC uploads. Resizing requires a matching completed preview. Effective resolution uses the fitted image area. A privacy hold before PDF publication prevents release.
- OC-MASTER-003 — PrintRenderer and Publication recheck authority. BidiPrintExperiment and inspect-print.py check the rendered artifact, mixed Arabic and English text, embedded fonts, media and QR. The A5 raster was inspected for shaping and order. SharedMultimediaSurvivesStudioAndAuthorizedPrint verifies high quality rendering and exclusion of a hidden note. Benchmark verifies a 500-page text PDF plus an accepted high-quality album with 12 distinct multi-megapixel JPEGs and 25 image-bearing pages.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M12-001 | RULE-M12-001 | Export the entire memory book or selected pages to PDF, including supported previous finalized versions. | Verified |
| REQ-M12-002 | RULE-M12-002 | Provide Standard PDF and High-Quality PDF modes for everyday retention and printing respectively. | Verified |
| REQ-M12-003 | RULE-M12-003 | Support A4 (210 × 297 mm), A5 (148 × 210 mm) and square (210 × 210 mm) pages, plus portrait and landscape for applicable sizes. | Verified |
| REQ-M12-004 | RULE-M12-004 | Allow page size selection at book creation; changing it later requires layout preview to avoid damaged designs. | Verified |
| REQ-M12-005 | RULE-M12-005 | Preserve photo placement, dimensions, rotation, layers, text formatting, colors, backgrounds, decorations and visible static design elements. | Implemented |
| REQ-M12-006 | RULE-M12-006 | Support Arabic, English, RTL/LTR and mixed-language text; embed fonts where licensing permits and preserve glyph shaping and readability. | Verified |
| REQ-M12-007 | RULE-M12-007 | Provide print preview, optional page numbers, clickable links and dynamic QR codes for appropriate interactive content. | Verified |
| REQ-M12-008 | RULE-M12-008 | Target effective image resolution of 300 DPI for high-quality print where original image resolution allows. Warn on insufficient resolution; do not claim to improve original detail. | Verified |
| REQ-M12-009 | RULE-M12-009 | Render audio, video, animations and other interactive elements through suitable static representations, authorized links or QR references rather than promising multimedia playback within PDF. | Verified |
| REQ-M12-010 | RULE-M12-010, RULE-M12-011 | Generate large PDF exports through background processing and notify the requester when the export completes. Authorize access to generated files. | Verified |

## M13 QR

- Existing implementation in QrReference, Publishing, Encoder covers Authenticated references.
- Initial gap — Style, gallery and print verification.
- Rules — RULE-M13-001, RULE-M13-002, RULE-M13-003, RULE-M13-004, RULE-M13-005, RULE-M13-006, RULE-M13-007, RULE-M13-008, RULE-M13-009.
- Test locations — LibraryFlow, StudioWorkflow, DependencyFlow.
- Validation — QR styling and gallery, category and external targets. Cross-space and deleted target denial and raster scan.
- OC-MASTER-003 — D23 uses current eligibility for each opaque QR reference. Publishing.EligibleCodes checks current destinations at save, review, print and resolution. StudioWorkflow and inspect-print.py verify quality warnings, dimensions and a decoded embedded QR. External destinations and physical scans are outside this run.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M13-001 | RULE-M13-001, RULE-M13-009 | Support QR references for audio, voice recordings, videos, memories, galleries, digital books and external links. | Implemented |
| REQ-M13-002 | RULE-M13-002 | Generate QR references automatically from a selected target, without requiring media re-upload. | Verified |
| REQ-M13-003 | RULE-M13-003, RULE-M13-004 | Support multiple QR elements per page, configurable position, size, color and accompanying caption; allow inclusion/exclusion during export. | Verified |
| REQ-M13-004 | RULE-M13-005 | Use stable platform-owned reference URLs for private content instead of direct storage URLs. Storage migrations should not invalidate these references. | Verified |
| REQ-M13-005 | RULE-M13-006 | Require authentication and current authorization to the target content for every private QR resolution. Possession of the QR code is never an access grant. | Verified |
| REQ-M13-006 | RULE-M13-005, RULE-M13-008 | Resolve an authorized reference to the appropriate audio, video, memory, gallery or book experience. Handle permanently removed or inaccessible targets without disclosing private information. | Verified |
| REQ-M13-007 | RULE-M13-007, RULE-M13-008 | Preserve references across applicable content/storage updates while the platform, reference and authorized target remain available; external destinations may become unavailable. | Verified |
| REQ-M13-008 | RULE-M13-004 | Preserve QR scanability through print export, including sufficient contrast, size and quiet zone; do not allow visual customization to silently produce unusable codes. | Verified |

## M14 Rediscovery

- Existing implementation in Journey, Housekeeping covers Date and location projections.
- Initial gap — Leap days, zones and favorites.
- Rules — RULE-M14-001, RULE-M14-002, RULE-M14-003, RULE-M14-004, RULE-M14-005, RULE-M14-006.
- Test locations — CategoryFlow, Benchmark, MembershipFlow, ExplorerFlow, NoticeFlow.
- Validation — Prior-year date match, milestones and location filters with local clock. Daily reminders include yesterday. A paged retrospective groups existing memories by month. A fixed clock exercises February 29 and missed local midnight across two zones. Notification targets return the applicable local date. Live location, prior-year and favorite queries exclude deleted memories and restrict shared access on hold.
- OC-MASTER-003 — Reminders checkpoints missed local dates. ExplorerFlow, MembershipFlow and NoticeFlow cover prior years, leap dates, restrictions and time zones.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M14-001 | RULE-M14-001 | On This Day surfaces memories that occurred on the corresponding calendar date in previous years. | Verified |
| REQ-M14-002 | RULE-M14-002 | Year in Review presents existing memories for a selected year, with an automatically assembled retrospective. | Verified |
| REQ-M14-003 | RULE-M14-003 | Memory Map shows recorded locations associated with memories and allows authorized opening of the corresponding memory. | Verified |
| REQ-M14-004 | RULE-M14-004 | Favorite Memories provides access to personal/shared favorite content as applicable. | Verified |
| REQ-M14-005 | RULE-M14-001, RULE-M14-002 | Integrate rediscovery with optional notifications and the couple's preferred language/time zone. | Verified |
| REQ-M14-006 | RULE-M14-005, RULE-M14-006 | Exclude unauthorized, deleted and time-locked content from discovery; do not require continuous location tracking. | Verified |

## M15 Capsules

- Existing implementation in Capsule, Capsules, Notify covers Sealing and time checks.
- Initial gap — Single recipient, draft and delivery limitations.
- Rules — RULE-M15-001, RULE-M15-002, RULE-M15-003, RULE-M15-004, RULE-M15-005, RULE-M15-006, RULE-M15-007.
- Test locations — CapsuleTests, StudioWorkflow, LibraryFlow, CapsuleFlow.
- Validation — Both mode, editable draft, optional image, immutable seal, time boundary and two opening notices. Voice bytes are checked through two host restarts, both recipient modes and a privacy hold. Exports, QR and book edits cannot expose sealed recordings.
- OC-MASTER-003 — D22 prohibits ordinary cancellation. CapsuleFlow and domain deadline checks exercise recipient isolation, attachment protection, restart and restriction precedence.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M15-001 | RULE-M15-001 | Create a capsule with required title and future opening date; optional description and image. | Verified |
| REQ-M15-002 | RULE-M15-002 | Support letter, audio, video, memory and memory-book content, addressed to the partner or both partners. | Implemented |
| REQ-M15-003 | RULE-M15-003, RULE-M15-004 | Allow editing before sealing. After sealing, the opening date is not editable and the capsule payload cannot be opened through the capsule before its opening time. | Verified |
| REQ-M15-004 | RULE-M15-005 | Notify intended recipient(s) when the capsule becomes available; keep it accessible to authorized recipients after opening. | Verified |
| REQ-M15-005 | RULE-M15-006 | Referencing an existing memory/book does not hide its original independently accessible content elsewhere. Do not claim such references are secret until the capsule opens. | Verified |
| REQ-M15-006 | RULE-M15-004, RULE-M15-007 | Enforce recipient authorization and privacy/deletion precedence throughout the lifecycle. | Verified |

## M16 Statistics

- Existing implementation in Journey.Stats covers Aggregates.
- Initial gap — Reuse, duration and date breakdowns.
- Rules — RULE-M16-001, RULE-M16-002, RULE-M16-003, RULE-M16-004.
- Test locations — Benchmark, MembershipFlow, NoticeFlow, ExplorerFlow.
- Validation — Null duration, special dates and reused-photo counts. 1,000 memories share one photo and ten locations. Empty, deleted and restricted libraries are checked across UTC+14 and UTC−10. Calendar, location, photo, book, memory and populated milestone counts are checked together.
- OC-MASTER-003 — JourneyReadModel, NoticeFlow and Benchmark compare distinct photos and locations with expected counts, including empty and deleted records.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M16-001 | RULE-M16-001 | Show time together when relationship start date is configured. | Verified |
| REQ-M16-002 | RULE-M16-002 | Show the number of memories, photos, books, recorded places and special dates. | Verified |
| REQ-M16-003 | RULE-M16-003 | Present meaningful statistics within the private couple space and derive them from authorized content. | Verified |
| REQ-M16-004 | RULE-M16-004 | Avoid public leaderboards, comparison between couples and relationship-health scoring. | Verified |

## M17 Notifications

- Existing implementation in Interactions, Notify, Push covers In-app and email, stored subscription.
- Initial gap — Delivery and aggregation missing.
- Rules — RULE-M17-001, RULE-M17-002, RULE-M17-003, RULE-M17-004, RULE-M17-005, RULE-M17-006, RULE-M17-007, RULE-M17-008, RULE-M17-009.
- Test locations — PushTests, DependencyFlow, StudioWorkflow, EmailOutboxTests, PushFlow, NoticeFlow, WorkerRaces.
- Validation — VAPID encryption, consent, expiry, inbox controls, notification job fan-out, aggregation and bilingual alerts. Controlled HTTP provider and local outbox exercised. SQL-backed delivery tested through the worker with a device registered twice and then removed. A notification link rechecks its destination. Aggregated autosaves, retry on one of two devices and consent withdrawal before retry are exercised.
- OC-MASTER-003 — NoticeFlow and PushTests exercise consent, aggregation, retry and destination authorization. DependencyFlow reads one notification, deletes it, checks its absence and marks the remainder read. External delivery is provider-dependent.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M17-001 | RULE-M17-001 | Support an in-app notification center, real-time delivery, unread count, mark as read, mark all as read and notification deletion. | Implemented |
| REQ-M17-002 | RULE-M17-002 | Support opt-in browser Web Push and email for invitations, security alerts and user-selected eligible events. | Implemented |
| REQ-M17-003 | RULE-M17-003 | Provide independent per-user preferences for memory activity, book activity, interactions, special dates, On This Day, Time Capsule, email and Web Push. | Verified |
| REQ-M17-004 | RULE-M17-004 | Essential security alerts cannot be disabled. Nonessential notifications respect personal preferences and channel consent. | Verified |
| REQ-M17-005 | RULE-M17-005 | Normally notify the other partner rather than the actor; account security alerts and export completion may notify the relevant actor/requester. | Verified |
| REQ-M17-006 | RULE-M17-006 | Open the related resource when a notification is selected, subject to current authorization and resource availability. | Verified |
| REQ-M17-007 | RULE-M17-007 | Aggregate frequent updates, especially book editing and auto-save, rather than sending an alert per minor change. | Verified |
| REQ-M17-008 | RULE-M17-008, RULE-M17-009 | Do not expose images or sensitive memory details in external notifications by default; do not send marketing or relationship/activity suggestions. | Verified |

## M18 Recovery

- Existing implementation in Recovery, Purge, Deletion covers Recovery requests and holds.
- Initial gap — Reassignment, dependencies and purge races.
- Rules — RULE-M18-001, RULE-M18-002, RULE-M18-003, RULE-M18-004, RULE-M18-005, RULE-M18-006, RULE-M18-007, RULE-M18-008, RULE-M18-009, RULE-M18-010.
- Test locations — RecoveryTests, DependencyFlow, CategoryFlow, StudioWorkflow, WorkerRaces, MembershipRaces, BookRaces.
- Validation — Joint approval, rejection, category reassignment and revision restore. Removed book photos use placeholders and categories use fallback. Restoration and approval races and a hold as a purge starts preserve protected data.
- OC-MASTER-003 — D17–D19 and D26 govern restricted data and revisions. MembershipFlow, WorkerRaces and AdvancedFlow exercise approval, held cleanup, explicit withdrawal and erasure.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M18-001 | RULE-M18-001 | Move ordinarily deleted memories, eligible photos/media and custom books to Recently Deleted for 30 days. | Verified |
| REQ-M18-002 | RULE-M18-002 | Allow either authorized partner to restore recoverable shared content during retention; restore valid associations without creating invalid memory state. | Verified |
| REQ-M18-003 | RULE-M18-003 | Early permanent deletion of ordinary shared content requires both partners' approval; automatically purge eligible content at retention expiry. | Verified |
| REQ-M18-004 | RULE-M18-004 | Personal privacy removal and account-deletion rights take priority over ordinary joint approval/retention rules. | Verified |
| REQ-M18-005 | RULE-M18-005 | Category deletion must not delete associated memories; ensure valid alternative categories. Category recovery itself was not expressly resolved. | Verified |
| REQ-M18-006 | RULE-M18-006 | Display affected media dependencies before deletion. Preserve unrelated references when an association is removed; show placeholders in books when a referenced asset is permanently removed. | Verified |
| REQ-M18-007 | RULE-M18-007, RULE-M18-009 | Support book lifecycle Draft → Finalized → New Revision → Finalized next version. Reopening a finalized book creates a new editable revision without losing the previous version. | Verified |
| REQ-M18-008 | RULE-M18-008 | Both partners may edit drafts and finalize; support previous version preview/export, book duplication, undo/redo and auto-save. Do not create a finalized version for every auto-save. | Verified |
| REQ-M18-009 | RULE-M18-010 | All versions, recovery copies and generated representations remain subject to authorization, privacy and legitimate deletion rights. | Verified |

## M19 Privacy

- Existing implementation in Access, Recovery, ExportJob covers Session checks and space restriction.
- Initial gap — In-flight operation and backup protection.
- Rules — RULE-M19-001, RULE-M19-002, RULE-M19-003, RULE-M19-004, RULE-M19-005, RULE-M19-006, RULE-M19-007, RULE-M19-008, RULE-M19-009, RULE-M19-010, RULE-M19-011, RULE-M19-012.
- Test locations — PolicyTests, LibraryFlow, AccountFlow, MembershipFlow, WorkerRaces, RealtimeFlow, MembershipRaces, CapsuleFlow, DownloadRaces.
- Validation — Transfer authorization boundaries, independent account hold and shared deletion approval. Cross-space and restricted access checks. Tests cover approval holds and independent account erasure requests preserving partner data. Queued purge and export are held after a restriction. SQL barriers cover authorization changes after rendering, decoding and lease transfer. Restricted content remains unavailable. Real transfers stop by the next 256 KiB check after logout, privacy restriction or export revocation.
- OC-MASTER-003 — D16–D25 cover account, upload and shared removal, retention and isolated recovery. AdvancedFlow, AccountFlow, DownloadRaces and RealtimeFlow check current access. DeploymentSecurity checks SQL and key policies. WorkerFlow verifies the insecure production configuration fails to start. StudioWorkflow checks the media rights policy returned with a print warning. The Arabic and English notices address retention of user rights and the inability to recall printed or downloaded copies. An isolated SQL Server reported encrypted transport and AES-256 TDE. The Release PrivateStorage assembly wrote and recovered a JPEG original and an upload part through an encrypted gocryptfs mount after remount. Both backing files had opaque names and encrypted contents. Validate actual deployment mounts and key custody independently.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M19-001 | RULE-M19-001 | Isolate every couple's data and authorize all access to memories, files, derivatives, books, search, notifications, QR references and exports. | Verified |
| REQ-M19-002 | RULE-M19-002 | Prohibit public profiles, public memories, public sharing links, guest access, routine third-party access and search-engine indexing of private content. Authentication and authorization are primary controls; indexing directives alone are insufficient. | Verified |
| REQ-M19-003 | RULE-M19-003 | Provide secure authentication, 2FA, session/device management and security history, integrated with M01. | Verified |
| REQ-M19-004 | RULE-M19-004 | Encrypt connections and stored private data/media; protect credentials, keys and backups. End-to-end encryption is not an approved requirement and must not be claimed. | Verified |
| REQ-M19-005 | RULE-M19-005 | Keep administrative access restricted, necessary and auditable; routine administrators cannot view, listen to, edit or directly delete private memories, photos, recordings or books. | Verified |
| REQ-M19-006 | RULE-M19-006 | Maintain activity and administrative audit trails without unnecessarily recording private content or secrets. | Verified |
| REQ-M19-007 | RULE-M19-007 | Provide automatic backups and tested recovery; ensure recovery procedures do not silently restore content that must remain removed for privacy reasons. | Verified |
| REQ-M19-008 | RULE-M19-008 | Users retain rights to their uploaded content. Do not sell user content, exploit it for advertising or use it for unrelated commercial purposes. | Implemented |
| REQ-M19-009 | RULE-M19-009 | Support independent personal account deletion and legitimate removal requests for personal content; neither requires the partner's consent. | Verified |
| REQ-M19-010 | RULE-M19-010 | Ordinary shared-space deletion requires both partners' approval. Account deletion must stop new shared operations and must not automatically erase the other partner's remaining data. | Verified |
| REQ-M19-011 | RULE-M19-011 | Revoke relevant sessions/access and protect all content derivatives when deletion or privacy restrictions apply; remove/hide affected content according to the applicable policy. | Verified |
| REQ-M19-012 | RULE-M19-012 | Respect media copyrights, licenses and external provider playback restrictions. Explain that previously downloaded or printed copies cannot be recalled. | Verified |

## M20 Administration

- Existing implementation in Administration, GovernanceRoutes covers Claim checks and catalogs.
- Initial gap — Incomplete administration and permission coverage.
- Rules — RULE-M20-001, RULE-M20-002, RULE-M20-003, RULE-M20-004, RULE-M20-005, RULE-M20-006, RULE-M20-007, RULE-M20-008.
- Test locations — PolicyTests, LibraryFlow, AdminFlow, ExplorerFlow.
- Validation — Separate permission checks, couple metadata, settings, health, audit and topic-only support. Catalog operators cannot edit settings. Tests exercise all eight administrative writes across the eight grants, audit events, catalog rejection and retirement.
- OC-MASTER-003 — GovernanceRoutes, OperationsAdmin and Backups use specific grants. AdminFlow checks separate grants and audit. AdvancedFlow checks storage, search maintenance and restricted backup verification. Operator rights declarations require independent license review.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M20-001 | RULE-M20-001 | Provide a separate administration interface with platform dashboard and aggregate statistics. | Verified |
| REQ-M20-002 | RULE-M20-002 | Manage user accounts and couple spaces through approved operational actions; view basic account information, memory counts and storage usage; disable/reactivate accounts. | Verified |
| REQ-M20-003 | RULE-M20-003 | Manage default categories and their catalog images/settings, affecting new spaces without automatically changing existing ones. | Verified |
| REQ-M20-004 | RULE-M20-004 | Manage book page templates, book themes, space themes, Arabic/English fonts, stickers, decorations, frames and backgrounds. | Implemented |
| REQ-M20-005 | RULE-M20-005 | Add and update catalog content without requiring a new application publication; activate/deactivate design assets for new use without breaking existing books. | Verified |
| REQ-M20-006 | RULE-M20-006 | Provide storage monitoring, system settings, audit logs, system health and support management. | Verified |
| REQ-M20-007 | RULE-M20-007 | Audit all administrative actions and enforce restricted access. Routine admin access to private photos, messages, audio, videos, books and direct modification/deletion of memories is prohibited. | Verified |
| REQ-M20-008 | RULE-M20-008 | Exclude billing, subscriptions, payment management and commercial storage packages from the initial admin scope. | Verified |

## M21 Portability

- Existing implementation in Publishing, ExportJob.Package covers World and personal archive generation.
- Initial gap — Per-scope evidence and completeness.
- Rules — RULE-M21-001, RULE-M21-002, RULE-M21-003, RULE-M21-004, RULE-M21-005, RULE-M21-006, RULE-M21-007, RULE-M21-008.
- Test locations — DependencyFlow, LibraryFlow, StudioWorkflow, WorkerRaces, NoticeFlow, CapsuleFlow, DownloadRaces.
- Validation — Personal, memory, category, world and historical PDF exercised. Manifest includes media attributes and deduplicated originals. Mid-generation privacy, session loss, revocation and worker takeover produce no stale package or duplicate completion alert.
- OC-MASTER-003 — ExportJob uses a versioned manifest and bounded streaming. AdvancedFlow reimports a real ZIP and compares original bytes. Publication and download tests cover changing access. AdvancedFlow reverses a mixed import and confirms that an edited memory survives. DependencyFlow verifies the exported history field allowlist.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M21-001 | RULE-M21-001 | Download original authorized photographs, videos, audio and other supported attachments. | Verified |
| REQ-M21-002 | RULE-M21-002 | Export an individual memory with its authorized media and associated information. | Verified |
| REQ-M21-003 | RULE-M21-002 | Export all authorized memories in a selected category. | Verified |
| REQ-M21-004 | RULE-M21-003 | Export books and eligible previous versions in PDF through M12. | Verified |
| REQ-M21-005 | RULE-M21-004 | Provide Export Our World for the couple's authorized shared memories, media, books and related data in an organized portable package. | Verified |
| REQ-M21-006 | RULE-M21-005 | Support independent personal data export, subject to privacy and recipient access rules. | Verified |
| REQ-M21-007 | RULE-M21-006, RULE-M21-007 | Authorize export requests and access to generated files; notify the requester upon completion. Avoid unnecessary duplication of large files. | Verified |
| REQ-M21-008 | RULE-M21-008 | Do not require a commercial subscription to regain access to authorized personal data; no subscription model is currently approved. | Verified |

## M22 Localization

- Existing implementation in ProblemMiddleware, Messages covers Culture and status translation.
- Initial gap — Field and business errors incomplete.
- Rules — RULE-M22-001, RULE-M22-002, RULE-M22-003, RULE-M22-004, RULE-M22-005, RULE-M22-006, RULE-M22-007.
- Test locations — PolicyTests, Experiments, StudioWorkflow, MembershipFlow, AdminFlow, NoticeFlow, ExplorerFlow.
- Validation — Bilingual business errors and validation fields, locale and direction metadata. Mixed PDF text and localized fields exercised. A retired Arabic template retains text and styling. Opposite sides of the date line produce independent durations. Independent bilingual category snapshots survive catalog updates and reset.
- OC-MASTER-003 — Errors, SharedActivity, locale metadata and catalog labels keep stable codes and bilingual display strings. LocalizedValidation, ExplorerFlow and the PDF inspection cover representative text. StudioWorkflow preserves the linked, rotated bilingual canvas text through a revision and PDF export. Full visual review of mixed-script layouts remains external.

| Requirement | Applicable rules | Scope | Status |
|---|---|---|---|
| REQ-M22-001 | RULE-M22-001 | Support Arabic and English throughout the website, including navigation, account screens, memory management, book tools and administration. | Implemented |
| REQ-M22-002 | RULE-M22-002 | Support RTL and LTR layout and locale-appropriate typography. | Implemented |
| REQ-M22-003 | RULE-M22-003 | Support Arabic and English notifications, default catalog labels and book templates. | Verified |
| REQ-M22-004 | RULE-M22-004 | Preserve mixed-language user content, bidirectional text and original user-entered descriptions; do not automatically translate or alter memories. | Verified |
| REQ-M22-005 | RULE-M22-005 | Allow each partner to switch their own interface language independently at any time. | Verified |
| REQ-M22-006 | RULE-M22-006 | Support localized date/time presentation and local time zones; use consistent time semantics for reminders, timelines, relationship duration and capsule opening. | Verified |
| REQ-M22-007 | RULE-M22-007 | Preserve bilingual rendering in the free canvas, reader, PDF and exported text. | Verified |

## Quality requirements

NFR-02 covers the security tests and isolated encryption checks under M19. NFR-03 is verified only for the [measured local workload](OC-MASTER-003.md#performance). Production traffic and larger concurrent tenant populations are untested.

| ID | Area | Scope | Status |
|---|---|---|---|
| NFR-01 | Privacy and tenant isolation | Every private resource and access path must be authorized, including derivatives, search, QR, notifications and exports. Test cross-couple denial. | Verified |
| NFR-02 | Account and data security | Secure authentication, encryption in transit/at rest, least privilege, safe file validation, session management and audited admin operations. | Verified |
| NFR-03 | API responsiveness | Initial target: regular API requests below 500 ms at P95 under a defined test load. Excludes long-running media/PDF jobs; workload and environment must be specified before measurement. | Verified |
| NFR-04 | Large gallery/library performance | Pagination, lazy loading, optimized thumbnails/previews and virtual scrolling where suitable; avoid loading all original files into a page. | Verified |
| NFR-05 | Large upload resilience | Chunked/resumable uploads, progress reporting and recovery from network interruptions. | Verified |
| NFR-06 | Background processing | Process expensive PDF/video work asynchronously in the product; expose progress/result as appropriate and handle failures safely. | Verified |
| NFR-07 | Collaboration integrity | Real-time synchronization, presence and conflict protection; no silent loss of partner edits. | Verified |
| NFR-08 | Book rendering scalability | Load pages on demand for large books; validate the approved 500-page limit and PDF feasibility. | Verified |
| NFR-09 | Query efficiency | Optimize and index database queries based on verified access patterns. | Verified |
| NFR-10 | Reliability and recovery | Automatic backups and tested restore; enforce data integrity, privacy removal and retention policies across recovery. | Verified |
| NFR-11 | Extensibility and maintainability | Modular design, testable boundaries and replaceable storage provider; avoid unnecessary coupling to hosting services. | Implemented |
| NFR-12 | Responsive design and accessibility | Provide usable desktop and mobile web experience; accessible controls, keyboard navigation and readable visual/text design. Detailed accessibility target remains to be selected. | Deferred |
| NFR-13 | Localization and fidelity | Arabic/English, RTL/LTR and mixed-language rendering across the interface, reader and PDF. | Verified |
| NFR-14 | Observability | Monitor application health, errors and performance without exposing sensitive content in logs. | Implemented |
| NFR-15 | Portability | Preserve original media and support authorized exports; do not tie stable QR references to physical storage URLs. | Verified |
