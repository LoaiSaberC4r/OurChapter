# REST operation inventory

The 96 operations below are generated from the test host. Parameter names appear in parentheses. See README.md for validation, errors, visibility, transport and lifecycle rules.

| Method | Route | Required access | Input | Success |
|---|---|---|---|---|
| GET | /api/v1/account | Account | — | 200 Profile |
| PUT | /api/v1/account | Account | Preferences | 200 — |
| POST | /api/v1/account/codes | Account | Credentials | 200 string[] |
| POST | /api/v1/account/delete | Account | Credentials | 200 string[] |
| POST | /api/v1/account/email/confirm | Account | Proof | 200 — |
| POST | /api/v1/account/email/request | Account | SendCode | 200 — |
| POST | /api/v1/account/enable | Account | Credentials | 200 string[] |
| GET | /api/v1/account/history | Account | — | 200 SecurityEvent[] |
| POST | /api/v1/account/password | Account | Credentials | 200 string[] |
| GET | /api/v1/account/sessions | Account | — | 200 DeviceInfo[] |
| DELETE | /api/v1/account/sessions/{id} | Account | — (id) | 200 — |
| POST | /api/v1/account/setup | Account | Credentials | 200 string[] |
| GET | /api/v1/admin/accounts | accounts.manage | — (offset) | 200 AccountInfo[] |
| PUT | /api/v1/admin/accounts/{id}/suspension | accounts.manage | — (id, suspended) | 200 — |
| GET | /api/v1/admin/audit | audit.read | — (offset) | 200 AuditView[] |
| GET | /api/v1/admin/catalog | catalog.manage | — | 200 CatalogView[] |
| POST | /api/v1/admin/catalog | catalog.manage | CatalogInput | 200 Receipt |
| PUT | /api/v1/admin/catalog/{id} | catalog.manage | CatalogInput (id) | 200 Receipt |
| POST | /api/v1/admin/jobs/{id}/retry | jobs.retry | — (id) | 200 — |
| GET | /api/v1/admin/stats | platform.read | — | 200 PlatformStats |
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
| PUT | /api/v1/books/{id}/canvas | Active membership or pending founder | BookEdit (id) | 200 Receipt |
| GET | /api/v1/books/{id}/chapters | Active membership or pending founder | — (id) | 200 AnonymousTypeOfstringAndIEnumerableOfGuid[] |
| POST | /api/v1/books/{id}/duplicate | Active membership or pending founder | — (id, operation) | 200 Receipt |
| POST | /api/v1/books/{id}/finalize | Active membership or pending founder | Transition (id) | 200 Receipt |
| POST | /api/v1/books/{id}/layout | Active membership or pending founder | ApplyLayout (id) | 200 Receipt |
| PUT | /api/v1/books/{id}/pages | Active membership or pending founder | PageEdit (id) | 200 Receipt |
| GET | /api/v1/books/{id}/pages/{page} | Active membership or pending founder | — (id, page) | 200 Canvas |
| POST | /api/v1/books/{id}/redo | Active membership or pending founder | Transition (id) | 200 Receipt |
| POST | /api/v1/books/{id}/reopen | Active membership or pending founder | Transition (id) | 200 Receipt |
| GET | /api/v1/books/{id}/revisions | Active membership or pending founder | — (id, after) | 200 RevisionInfo[] |
| GET | /api/v1/books/{id}/revisions/{number} | Active membership or pending founder | — (id, number) | 200 Design |
| POST | /api/v1/books/{id}/undo | Active membership or pending founder | Transition (id) | 200 Receipt |
| GET | /api/v1/books/automatic | Active membership or pending founder | — (Search, Category, Tag, Location, From, Until, Offset, Limit, View) | 200 PageOfMemoryCard |
| POST | /api/v1/books/quick | Active membership or pending founder | QuickBook | 200 Receipt |
| POST | /api/v1/capsules | Member and capsule policy | DraftCapsule | 200 Receipt |
| GET | /api/v1/capsules | Member and capsule policy | — | 200 CapsuleView[] |
| GET | /api/v1/capsules/{id}/contents | Member and capsule policy | — (id) | 200 Payload |
| GET | /api/v1/capsules/{id}/media/{file} | Member and capsule policy | — (id, file) | 200 stream |
| POST | /api/v1/capsules/{id}/seal | Member and capsule policy | — (id, version) | 200 — |
| GET | /api/v1/catalog | Account | — | 200 CatalogView[] |
| GET | /api/v1/categories | Active membership or pending founder | — | 200 CategoryView[] |
| POST | /api/v1/categories | Active membership or pending founder | CategoryInput | 200 Receipt |
| PUT | /api/v1/categories/{id} | Active membership or pending founder | CategoryInput (id) | 200 Receipt |
| GET | /api/v1/deleted | Active membership or pending founder | — (offset) | 200 DeletedItem[] |
| POST | /api/v1/deleted | Active membership or pending founder | RemovalInput | 200 Receipt |
| POST | /api/v1/deleted/{id}/approve | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/reject | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/request | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/deleted/{id}/restore | Active membership or pending founder | — (id, version) | 200 Receipt |
| POST | /api/v1/exports | Requester and source access | OutputRequest | 202 Receipt |
| GET | /api/v1/exports/{id} | Requester and source access | — (id) | 200 OutputInfo |
| DELETE | /api/v1/exports/{id} | Requester and source access | — (id) | 200 — |
| GET | /api/v1/exports/{id}/download | Requester and source access | — (id) | 200 stream |
| POST | /api/v1/interactions | Active membership or pending founder | InteractionInput | 200 Receipt |
| GET | /api/v1/interactions | Active membership or pending founder | — (target, resource, offset) | 200 InteractionView[] |
| DELETE | /api/v1/interactions/{id} | Active membership or pending founder | — (id) | 200 — |
| POST | /api/v1/invitations | Active membership or pending founder | Invite | 200 Receipt |
| DELETE | /api/v1/invitations | Active membership or pending founder | — | 200 — |
| POST | /api/v1/invitations/accept | Matching verified account | Answer | 200 — |
| POST | /api/v1/invitations/reject | Matching verified account | Answer | 200 — |
| POST | /api/v1/invitations/resend | Active membership or pending founder | — | 200 Receipt |
| GET | /api/v1/journey | Active membership or pending founder | — | 200 JourneyStats |
| GET | /api/v1/journey/{mode} | Active membership or pending founder | — (mode, year, location, offset) | 200 MemoryCard[] |
| GET | /api/v1/locale | Account | — | 200 AnonymousTypeOfstringAndstringAndstring |
| GET | /api/v1/media | Owner or authorized member | — (offset) | 200 AssetInfo[] |
| GET | /api/v1/media/{id} | Owner or authorized member | — (id, preview, original) | 200 stream |
| POST | /api/v1/media/uploads | Owner or authorized member | Upload[] | 200 UploadState[] |
| GET | /api/v1/media/uploads/{id} | Owner or authorized member | — (id) | 200 UploadState |
| PUT | /api/v1/media/uploads/{id} | Owner or authorized member | bytes (id, offset) | 200 UploadState |
| GET | /api/v1/memories | Active membership or pending founder | — (Search, Category, Tag, Location, From, Until, Offset, Limit, View) | 200 PageOfMemoryCard |
| POST | /api/v1/memories | Active membership or pending founder | MemoryContent | 200 Receipt |
| GET | /api/v1/memories/{id} | Active membership or pending founder | — (id) | 200 MemoryView |
| PUT | /api/v1/memories/{id} | Active membership or pending founder | MemoryContent (id, version) | 200 Receipt |
| GET | /api/v1/notifications | Account | — (unread, offset) | 200 NoticeView[] |
| POST | /api/v1/notifications/{id}/read | Account | — (id) | 200 — |
| POST | /api/v1/notifications/push | Account | Subscribe | 200 Receipt |
| DELETE | /api/v1/notifications/push/{id} | Account | — (id) | 200 — |
| POST | /api/v1/privacy | Active membership or pending founder | PrivacyInput | 202 Receipt |
| POST | /api/v1/qr | Active membership or pending founder | ReferenceRequest | 200 Receipt |
| GET | /api/v1/qr/{id} | Active membership or pending founder | — (id) | 200 TargetInfo |
| DELETE | /api/v1/qr/{id} | Active membership or pending founder | — (id) | 200 — |
| GET | /api/v1/qr/{id}/image | Active membership or pending founder | — (id) | 200 stream |
| GET | /api/v1/space | Active membership or pending founder | — | 200 SpaceDetails |
| POST | /api/v1/space | Unpaired account | Personalize | 200 Receipt |
| PUT | /api/v1/space | Active membership or pending founder | Personalize | 200 Receipt |
