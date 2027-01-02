# REST operation inventory

The 226 operations below are generated from the test host. Parameter names appear in parentheses. See README.md for validation, errors, visibility, transport and lifecycle rules.

| Method | Route | Required access | Input | Success |
|---|---|---|---|---|
| GET | /api/v1/account | Account | — | 200 Profile |
| PUT | /api/v1/account | Account | Preferences | 200 — |
| POST | /api/v1/account/codes | Account | Credentials | 200 string[] |
| POST | /api/v1/account/delete | Account | Credentials | 200 string[] |
| POST | /api/v1/account/disable | Account | Credentials | 200 string[] |
| POST | /api/v1/account/email/confirm | Account | Proof | 200 — |
| POST | /api/v1/account/email/request | Account | SendCode | 200 — |
| POST | /api/v1/account/enable | Account | Credentials | 200 string[] |
| GET | /api/v1/account/history | Account | — | 200 SecurityEvent[] |
| POST | /api/v1/account/password | Account | Credentials | 200 string[] |
| POST | /api/v1/account/recover-factor | Account | Credentials | 200 string[] |
| GET | /api/v1/account/security | Account | — | 200 SecuritySummary |
| GET | /api/v1/account/security/history | Account | — | 200 SecurityEvent[] |
| GET | /api/v1/account/sessions | Account | — | 200 DeviceInfo[] |
| DELETE | /api/v1/account/sessions/{id} | Account | — (id) | 200 — |
| POST | /api/v1/account/sessions/{id}/revoke | Account | — (id) | 200 — |
| POST | /api/v1/account/sessions/revoke-all | Account | — | 200 — |
| POST | /api/v1/account/sessions/revoke-others | Account | — | 200 — |
| POST | /api/v1/account/setup | Account | Credentials | 200 string[] |
| GET | /api/v1/activities | Active membership or pending founder | — (before) | 200 AuditView[] |
| POST | /api/v1/activities/export | Active membership or pending founder | — (operation) | 200 Receipt |
| GET | /api/v1/activities/personal | Active membership or pending founder | — (before) | 200 AuditView[] |
| GET | /api/v1/activity | Active membership or pending founder | — (offset) | 200 AuditView[] |
| GET | /api/v1/admin/accounts | accounts.manage | — (offset) | 200 AccountInfo[] |
| GET | /api/v1/admin/accounts/{id}/permissions | permissions.manage | — (id) | 200 PermissionSet |
| PUT | /api/v1/admin/accounts/{id}/permissions | permissions.manage | PermissionSet (id) | 200 PermissionSet |
| PUT | /api/v1/admin/accounts/{id}/suspension | accounts.manage | — (id, suspended) | 200 — |
| GET | /api/v1/admin/audit | audit.read | — (offset) | 200 AuditView[] |
| GET | /api/v1/admin/backups | backup.manage | — (offset) | 200 BackupStatus[] |
| POST | /api/v1/admin/backups | backup.manage | — (operation) | 202 Receipt |
| GET | /api/v1/admin/backups/{id} | backup.manage | — (id) | 200 BackupStatus |
| POST | /api/v1/admin/backups/{id}/verify | backup.manage | — (id, until) | 202 Receipt |
| GET | /api/v1/admin/catalog | catalog.manage | — | 200 CatalogView[] |
| POST | /api/v1/admin/catalog | catalog.manage | CatalogInput | 200 Receipt |
| PUT | /api/v1/admin/catalog/{id} | catalog.manage | CatalogInput (id) | 200 Receipt |
| POST | /api/v1/admin/catalog/assets | catalog.manage | bytes (kind, rightsConfirmed, fileName) | 200 CatalogAssetView |
| GET | /api/v1/admin/couples | couples.read | — (offset) | 200 CoupleInfo[] |
| GET | /api/v1/admin/health | platform.read | — (offset) | 200 ServiceHealth |
| GET | /api/v1/admin/jobs | jobs.manage | — (kind, state, offset) | 200 JobView[] |
| GET | /api/v1/admin/jobs/{id} | jobs.manage | — (id) | 200 JobView |
| POST | /api/v1/admin/jobs/{id}/cancel | jobs.manage | — (id) | 200 — |
| POST | /api/v1/admin/jobs/{id}/retry | jobs.retry | — (id) | 200 — |
| GET | /api/v1/admin/permissions | permissions.manage | — | 200 string[] |
| POST | /api/v1/admin/search/rebuild | search.manage | — (space, operation) | 200 Receipt |
| GET | /api/v1/admin/security | security.read | — | 200 SecurityCount[] |
| GET | /api/v1/admin/settings | settings.manage | — | 200 CatalogView[] |
| POST | /api/v1/admin/settings | settings.manage | CatalogInput | 200 Receipt |
| PUT | /api/v1/admin/settings/{id} | settings.manage | CatalogInput (id) | 200 Receipt |
| GET | /api/v1/admin/statistics | platform.read | — | 200 PlatformStats |
| GET | /api/v1/admin/stats | platform.read | — | 200 PlatformStats |
| GET | /api/v1/admin/storage/health | storage.manage | — | 200 StorageHealth |
| GET | /api/v1/admin/storage/reconciliation | storage.manage | — | 200 JobView[] |
| POST | /api/v1/admin/storage/reconciliation | storage.manage | — (operation) | 200 Receipt |
| GET | /api/v1/admin/support | support.manage | — (offset) | 200 TicketView[] |
| POST | /api/v1/admin/support/{id}/resolve | support.manage | — (id, version) | 200 — |
| POST | /api/v1/auth/login | Anonymous | Login | 200 AuthPair |
| POST | /api/v1/auth/logout | Account | — | 200 — |
| POST | /api/v1/auth/refresh | Anonymous | Rotate | 200 AuthPair |
| POST | /api/v1/auth/register | Anonymous | Register | 202 — |
| POST | /api/v1/auth/reset/confirm | Anonymous | Proof | 200 — |
| POST | /api/v1/auth/reset/request | Anonymous | SendCode | 200 — |
| POST | /api/v1/auth/verify/confirm | Anonymous | Proof | 200 — |
| POST | /api/v1/auth/verify/request | Anonymous | SendCode | 200 — |
| GET | /api/v1/books | Active membership or pending founder | — (draft, offset) | 200 BookInfo[] |
| POST | /api/v1/books | Active membership or pending founder | NewBook | 200 Receipt |
| GET | /api/v1/books/{id} | Active membership or pending founder | — (id) | 200 BookView |
| GET | /api/v1/books/{id}/activities | Active membership or pending founder | — (id, before) | 200 AuditView[] |
| PUT | /api/v1/books/{id}/bookmark | Active membership or pending founder | Anchor (id) | 200 Anchor |
| PUT | /api/v1/books/{id}/canvas | Active membership or pending founder | BookEdit (id) | 200 Receipt |
| GET | /api/v1/books/{id}/chapters | Active membership or pending founder | — (id) | 200 AnonymousTypeOfGuidAndstringAndIEnumerableOfGuid[] |
| POST | /api/v1/books/{id}/duplicate | Active membership or pending founder | — (id, operation) | 200 Receipt |
| POST | /api/v1/books/{id}/finalize | Active membership or pending founder | Transition (id) | 200 Receipt |
| POST | /api/v1/books/{id}/layout | Active membership or pending founder | ApplyLayout (id) | 200 Receipt |
| GET | /api/v1/books/{id}/manifest | Active membership or pending founder | — (id, revision) | 200 Manifest |
| PUT | /api/v1/books/{id}/pages | Active membership or pending founder | PageEdit (id) | 200 Receipt |
| GET | /api/v1/books/{id}/pages/{page} | Active membership or pending founder | — (id, page, revision) | 200 Canvas |
| GET | /api/v1/books/{id}/pages/{page}/source | Active membership or pending founder | — (id, page) | 200 RefreshPreview |
| POST | /api/v1/books/{id}/pages/{page}/source | Active membership or pending founder | RefreshSource (id, page) | 200 Receipt |
| POST | /api/v1/books/{id}/preview | Active membership or pending founder | PreviewRequest (id) | 200 Receipt |
| GET | /api/v1/books/{id}/quality | Active membership or pending founder | — (id) | 200 Warning[] |
| POST | /api/v1/books/{id}/redo | Active membership or pending founder | Transition (id) | 200 Receipt |
| POST | /api/v1/books/{id}/regeneration | Active membership or pending founder | Generate (id) | 200 Receipt |
| POST | /api/v1/books/{id}/regeneration/{proposalId}/accept | Active membership or pending founder | AcceptInput (id, proposalId) | 200 Receipt |
| POST | /api/v1/books/{id}/reopen | Active membership or pending founder | Transition (id) | 200 Receipt |
| GET | /api/v1/books/{id}/revisions | Active membership or pending founder | — (id, after) | 200 RevisionInfo[] |
| GET | /api/v1/books/{id}/revisions/{number} | Active membership or pending founder | — (id, number) | 200 Design |
| POST | /api/v1/books/{id}/revisions/{number}/restore | Active membership or pending founder | Transition (id, number) | 200 Receipt |
| POST | /api/v1/books/{id}/undo | Active membership or pending founder | Transition (id) | 200 Receipt |
| GET | /api/v1/books/{id}/versions/compare | Active membership or pending founder | — (id, from, to) | 200 Difference[] |
| GET | /api/v1/books/automatic | Active membership or pending founder | — (Search, Category, Tag, Location, From, Until, Offset, Limit, View, Creator, Sort, Favorites, Categories, Tags, AllCategories, AllTags, ModifiedFrom, ModifiedUntil, MediaType, Favorite, Book, After) | 200 PageOfMemoryCard |
| GET | /api/v1/books/generation/jobs | Requester and active membership | — | 200 string[] |
| POST | /api/v1/books/generation/jobs | Requester and active membership | Generate | 202 Receipt |
| GET | /api/v1/books/generation/jobs/{id} | Requester and active membership | — (id) | 200 WorkStatus |
| POST | /api/v1/books/generation/jobs/{id}/accept | Requester and active membership | AcceptInput (id) | 200 Receipt |
| POST | /api/v1/books/generation/jobs/{id}/cancel | Requester and active membership | — (id) | 200 Receipt |
| GET | /api/v1/books/generation/jobs/{id}/items | Requester and active membership | — (id, offset) | 200 ItemResult[] |
| GET | /api/v1/books/generation/jobs/{id}/proposals | Requester and active membership | — (id) | 200 Proposals |
| POST | /api/v1/books/generation/preview | Active membership or pending founder | Generate | 200 GenerationPreview |
| GET | /api/v1/books/playback | Account | — | 200 AnonymousTypeOfMediaRightsAndbooleanAndbooleanAndbooleanAndbooleanAndAnonymousTypeOfintAndintAndintAndbooleanAndString[]AndstringAndstringAndString[] |
| POST | /api/v1/books/quick | Active membership or pending founder | QuickBook | 200 Receipt |
| POST | /api/v1/books/search | Active membership or pending founder | ShelfQuery | 200 BookInfo[] |
| POST | /api/v1/capsules | Member and capsule policy | DraftCapsule | 200 Receipt |
| GET | /api/v1/capsules | Member and capsule policy | — (offset) | 200 CapsuleView[] |
| PUT | /api/v1/capsules/{id} | Member and capsule policy | DraftCapsule (id) | 200 Receipt |
| GET | /api/v1/capsules/{id}/contents | Member and capsule policy | — (id) | 200 Payload |
| GET | /api/v1/capsules/{id}/media/{file} | Member and capsule policy | — (id, file) | 200/206 stream |
| POST | /api/v1/capsules/{id}/seal | Member and capsule policy | — (id, version) | 200 — |
| GET | /api/v1/catalog | Account | — | 200 CatalogView[] |
| GET | /api/v1/catalog/assets/{id} | Account | — (id) | 200/206 stream |
| GET | /api/v1/categories | Active membership or pending founder | — | 200 CategoryView[] |
| POST | /api/v1/categories | Active membership or pending founder | CategoryInput | 200 Receipt |
| PUT | /api/v1/categories/{id} | Active membership or pending founder | CategoryInput (id) | 200 Receipt |
| GET | /api/v1/categories/{id}/impact | Active membership or pending founder | — (id) | 200 CategoryImpact |
| POST | /api/v1/categories/{id}/reset | Active membership or pending founder | — (id, version) | 200 Receipt |
| GET | /api/v1/categories/default-image | Active membership or pending founder | — | 200 image/svg+xml |
| PUT | /api/v1/categories/reorder | Active membership or pending founder | CategoryReorderInput | 200 CategoryView[] |
| GET | /api/v1/deleted | Active membership or pending founder | — (offset, kind) | 200 DeletedItem[] |
| POST | /api/v1/deleted | Active membership or pending founder | RemovalInput | 200 Receipt |
| POST | /api/v1/deleted/{id}/approve | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/reject | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/request | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/restore | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/exports | Requester and source access | OutputRequest | 202 Receipt |
| GET | /api/v1/exports/{id} | Requester and source access | — (id) | 200 OutputInfo |
| DELETE | /api/v1/exports/{id} | Requester and source access | — (id) | 200 — |
| GET | /api/v1/exports/{id}/download | Requester and source access | — (id) | 200/206 stream |
| GET | /api/v1/exports/books/{id} | Requester and source access | — (id) | 200 PrintReceipt[] |
| POST | /api/v1/imports | Requester and active membership | bytes (operation, format) | 200 Receipt |
| GET | /api/v1/imports/{id} | Requester and active membership | — (id) | 200 WorkStatus |
| POST | /api/v1/imports/{id}/cancel | Requester and active membership | — (id) | 200 Receipt |
| POST | /api/v1/imports/{id}/confirm | Requester and active membership | ConfirmImport (id) | 202 Receipt |
| GET | /api/v1/imports/{id}/items | Requester and active membership | — (id, offset) | 200 ItemResult[] |
| PUT | /api/v1/imports/{id}/mappings | Requester and active membership | ImportMapping (id) | 200 Receipt |
| GET | /api/v1/imports/{id}/preview | Requester and active membership | — (id) | 200 ImportPreview |
| GET | /api/v1/imports/{id}/report | Requester and active membership | — (id) | 200 WorkStatus |
| POST | /api/v1/imports/{id}/retry | Requester and active membership | — (id) | 200 Receipt |
| POST | /api/v1/imports/{id}/reverse | Requester and active membership | — (id, operation) | 200 Receipt |
| GET | /api/v1/imports/reversals/{id} | Requester and active membership | — (id) | 200 WorkStatus |
| POST | /api/v1/imports/reversals/{id}/cancel | Requester and active membership | — (id) | 200 Receipt |
| GET | /api/v1/imports/reversals/{id}/items | Requester and active membership | — (id, offset) | 200 ItemResult[] |
| POST | /api/v1/interactions | Active membership or pending founder | InteractionInput | 200 Receipt |
| GET | /api/v1/interactions | Active membership or pending founder | — (target, resource, offset) | 200 InteractionView[] |
| PUT | /api/v1/interactions/{id} | Active membership or pending founder | CommentEdit (id) | 200 Receipt |
| DELETE | /api/v1/interactions/{id} | Active membership or pending founder | — (id, version) | 200 — |
| GET | /api/v1/invitations | Active membership or pending founder | — | 200 PendingInvitation |
| POST | /api/v1/invitations | Active membership or pending founder | Invite | 200 Receipt |
| DELETE | /api/v1/invitations | Active membership or pending founder | — | 200 — |
| POST | /api/v1/invitations/accept | Matching verified account | Answer | 200 — |
| POST | /api/v1/invitations/reject | Matching verified account | Answer | 200 — |
| POST | /api/v1/invitations/resend | Active membership or pending founder | — | 200 Receipt |
| GET | /api/v1/journey | Active membership or pending founder | — | 200 JourneyStats |
| GET | /api/v1/journey/{mode} | Active membership or pending founder | — (mode, year, location, offset) | 200 MemoryCard[] |
| POST | /api/v1/journey/pin | Active membership or pending founder | PinSearch | 200 PinPage |
| POST | /api/v1/journey/places | Active membership or pending founder | PlaceSearch | 200 Place[] |
| GET | /api/v1/journey/places | Active membership or pending founder | — (search, offset, pins) | 200 Place[] |
| GET | /api/v1/journey/review/{year} | Active membership or pending founder | — (year, offset) | 200 YearReview |
| GET | /api/v1/locale | Account | — | 200 AnonymousTypeOfstringAndstringAndstringAndstringAndDateTimeOffsetAndstringAndstring |
| GET | /api/v1/me/features | Account | — | 200 CurrentUserFeatures |
| GET | /api/v1/me/permissions | Account | — | 200 CurrentUserPermissions |
| GET | /api/v1/media | Owner or authorized member | — (offset, limit, kind, voice, scope, search, from, until, sort) | 200 AssetInfo[] |
| GET | /api/v1/media/{id} | Owner or authorized member | — (id, preview, original, playback, size) | 200/206 stream |
| GET | /api/v1/media/{id}/dependencies | Space member | — (id) | 200 Dependencies |
| GET | /api/v1/media/{id}/metadata | Owner or authorized member | — (id) | 200 MediaView |
| GET | /api/v1/media/{id}/quality | Owner or authorized member | — (id, widthMm, heightMm) | 200 MediaQuality |
| POST | /api/v1/media/{id}/regenerate-derivatives | Owner or authorized member | — (id, version, operation) | 200 Receipt |
| GET | /api/v1/media/{id}/similar | Owner or authorized member | — (id) | 200 Match[] |
| POST | /api/v1/media/grouping/accept | Owner or authorized member | AcceptGroup | 200 Receipt |
| POST | /api/v1/media/grouping/preview | Owner or authorized member | GroupInput | 200 ProposedGroup[] |
| POST | /api/v1/media/uploads | Owner or authorized member | Upload[] | 200 UploadState[] |
| DELETE | /api/v1/media/uploads/{id} | Owner or authorized member | — (id) | 200 — |
| GET | /api/v1/media/uploads/{id} | Owner or authorized member | — (id) | 200 UploadState |
| PUT | /api/v1/media/uploads/{id} | Owner or authorized member | bytes (id, offset) | 200 UploadState |
| POST | /api/v1/media/uploads/{id}/retry | Owner or authorized member | — (id) | 200 — |
| GET | /api/v1/memories | Active membership or pending founder | — (Search, Category, Tag, Location, From, Until, Offset, Limit, View, Creator, Sort, Favorites, Categories, Tags, AllCategories, AllTags, ModifiedFrom, ModifiedUntil, MediaType, Favorite, Book, After) | 200 PageOfMemoryCard |
| POST | /api/v1/memories | Active membership or pending founder | MemoryContent (operation) | 200 Receipt |
| GET | /api/v1/memories/{id} | Active membership or pending founder | — (id) | 200 MemoryView |
| PUT | /api/v1/memories/{id} | Active membership or pending founder | MemoryContent (id, version) | 200 Receipt |
| GET | /api/v1/memories/{id}/activities | Active membership or pending founder | — (id, before) | 200 AuditView[] |
| POST | /api/v1/memories/{id}/duplicate | Active membership or pending founder | CopyRequest (id) | 200 Receipt |
| GET | /api/v1/memories/{id}/duplicate-suggestions | Active membership or pending founder | — (id) | 200 Match[] |
| GET | /api/v1/memories/{id}/quality | Active membership or pending founder | — (id) | 200 Warning[] |
| POST | /api/v1/memories/bulk-operations | Requester and active membership | BulkRequest | 202 Receipt |
| GET | /api/v1/memories/bulk-operations | Requester and active membership | — (restore, offset) | 200 string[] |
| GET | /api/v1/memories/bulk-operations/{id} | Requester and active membership | — (id) | 200 WorkStatus |
| POST | /api/v1/memories/bulk-operations/{id}/cancel | Requester and active membership | — (id) | 200 Receipt |
| GET | /api/v1/memories/bulk-operations/{id}/items | Requester and active membership | — (id, offset) | 200 ItemResult[] |
| POST | /api/v1/memories/explore | Active membership or pending founder | Explore | 200 PageOfMemoryCard |
| POST | /api/v1/memories/filters | Requester and active membership | Explore | 200 Receipt |
| GET | /api/v1/memories/filters/{id} | Requester and active membership | — (id) | 200 Explore |
| GET | /api/v1/notifications | Account | — (unread, offset) | 200 NoticeView[] |
| DELETE | /api/v1/notifications/{id} | Account | — (id) | 200 integer or string |
| POST | /api/v1/notifications/{id}/read | Account | — (id) | 200 — |
| GET | /api/v1/notifications/{id}/target | Recipient and current target access | — (id) | 200 NoticeTarget |
| GET | /api/v1/notifications/push | Account | — | 200 PushConfiguration |
| POST | /api/v1/notifications/push | Account | Subscribe | 200 Receipt |
| DELETE | /api/v1/notifications/push/{id} | Account | — (id) | 200 — |
| POST | /api/v1/notifications/push/reconcile | Account | Subscribe | 200 Receipt |
| POST | /api/v1/notifications/read-all | Account | — | 200 integer or string |
| GET | /api/v1/notifications/unread | Account | — | 200 integer or string |
| POST | /api/v1/privacy | Active membership or pending founder | PrivacyInput | 202 Receipt |
| GET | /api/v1/privacy/{id} | Claimant only | — (id) | 200 PrivacyResult |
| POST | /api/v1/qr | Active membership or pending founder | ReferenceRequest | 200 Receipt |
| PUT | /api/v1/qr/{id} | Active membership or pending founder | Retarget (id) | 200 Receipt |
| GET | /api/v1/qr/{id} | Active membership or pending founder | — (id) | 200 TargetInfo |
| DELETE | /api/v1/qr/{id} | Active membership or pending founder | — (id) | 200 — |
| GET | /api/v1/qr/{id}/image | Active membership or pending founder | — (id) | 200/206 stream |
| GET | /api/v1/search | Active membership or pending founder | — (Q, Kind, Offset, Limit, From, Until, Category, Tag) | 200 SearchHit[] |
| GET | /api/v1/search/saved | Requester and active membership | — | 200 SavedFilter[] |
| POST | /api/v1/search/saved | Requester and active membership | SearchFilter | 200 Receipt |
| PUT | /api/v1/search/saved/{id} | Requester and active membership | SearchFilter (id) | 200 Receipt |
| DELETE | /api/v1/search/saved/{id} | Requester and active membership | — (id, version) | 200 — |
| GET | /api/v1/search/suggestions | Active membership or pending founder | — (q) | 200 SearchHit[] |
| GET | /api/v1/space | Active membership or pending founder | — | 200 SpaceDetails |
| POST | /api/v1/space | Unpaired account | Personalize | 200 Receipt |
| PUT | /api/v1/space | Active membership or pending founder | Personalize | 200 Receipt |
| GET | /api/v1/storage/breakdown | Active membership or pending founder | — | 200 StorageUsage |
| GET | /api/v1/storage/history | Active membership or pending founder | — | 200 StorageUsage[] |
| GET | /api/v1/storage/usage | Active membership or pending founder | — | 200 StorageUsage |
| POST | /api/v1/support | Account | — (topic) | 200 Receipt |
| GET | /api/v1/support | Account | — (offset) | 200 TicketView[] |
| GET | /api/v1/tags | Active membership or pending founder | — (offset) | 200 TagView[] |
| PUT | /api/v1/tags/{id} | Active membership or pending founder | RenameTag (id) | 200 Receipt |
| DELETE | /api/v1/tags/{id} | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/tags/{id}/merge | Active membership or pending founder | MergeTag (id) | 200 Receipt |
| GET | /api/v1/tags/{id}/usage | Active membership or pending founder | — (id) | 200 TagView |
| GET | /api/v1/tags/suggestions | Active membership or pending founder | — (q) | 200 TagView[] |
