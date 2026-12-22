# Business baseline

OC-MASTER-002 uses CMP-DOC-00 through CMP-DOC-10 v1.0. Originals were located in local project planning files outside the repository. The task attachment was the implementation brief. Original bytes are unchanged. SHA-256 fingerprints identify the reviewed copies.

- 00-Project-Index.md D559F7A11E45456A376CD9265AE1591AF537C412D38C54F5B486D76403CC729D
- 01-Product-Vision.md 7E35356CCB25AB2487583A509ACC977926D96230788C6BB1C93BF1140364121E
- 02-Business-Requirements.md 271423EF1B3B8D9183A25F6995E1DE5434D069F6A31C56DA7BFFFC037D8CD2DD
- 03-Business-Rules.md 4460CDC59878FF3870D4C2F7771ED00216EB33650BFB253304A252391507870C
- 04-Business-Decision-Log.md 3228566162EA119288EDBD4EC94FD9BABB2F751C8ABD3346652E26664189CBFB
- 05-Master-Roadmap.md D457108642E3B9ECE7460C961E33FA6A3A6C8CF0905E1C50BD1C02E57E89AC0F
- 06-Memory-Book-Studio.md 0721705EF49492AABAFB0FEB2C54001BF2E05F342578A4868AEEA7C17DC988E6
- 07-Privacy-And-Security.md F46DAE895A4F7B920133ED1FA9B2CD01F4D238F539B3D43483DF0FF7F34F6D90
- 08-Future-Roadmap.md 32B3F075E30BDE2F95C9DF2AFAF0C08965716C0CDCA650CC48160DBC6777E122
- 09-Project-Status.md 264FB771E8EA8F2ECE38E9ACF2CC19452905D01EF1BCFDCCAAAD0D23283BC551
- 10-Project-Glossary.md FF115960F289651375F4A676C6C9F08D30CD4652D0562E1285B2F9DE71E036A4

## Approved decisions

BR-01 covers restricted administration. BR-02 covers consent, essential alerts and aggregation. BR-03 and BR-04 govern single-use email invitations and equal membership. BR-05 and BR-06 govern independent category copies and fallback images. BR-07 through BR-09 govern independent custom layouts, dependency protection and revisions. BR-10 covers sealed capsules. BR-11 and BR-12 govern playback and print. BR-13 gives personal privacy precedence over joint deletion. BR-14 requires independent bilingual preferences. BR-15 sets the initial media, book and performance limits. All fifteen are approved. See [the traceability matrix](../development/Requirement-Traceability.md).

## OC-MASTER-003 delegated decision log

These decisions apply to the backend under the owner's delegation. The original BR decisions still govern. Their fingerprints above refer to the unchanged source documents.

| ID | Decision and rationale |
|---|---|
| D16 | Account deletion immediately withdraws shared access for both partners. Preserve the membership tombstone, shared contributions and sealed recipient material in a restricted space. This avoids unilateral transfer, destruction, separation or replacement. A surviving user can use independent account services. |
| D17 | Either partner can put disputed content under permanent restriction. Freeze the space and revoke derived publications together because a revision, archive or cross-reference may contain the disputed material. No owner is inferred from a title, an edit or a relationship. Only the claimant sees the disposition. There is no administrative release shortcut. |
| D18 | Only the uploader can explicitly withdraw a shared upload with its current version. The asset becomes an unreadable tombstone, including when used by a memory. Remove chunks, originals and derivatives through durable work. Preserve structural IDs to protect the other partner’s authored records. An ordinary privacy claim alone never consents to byte destruction. |
| D19 | Retire credentials, sessions, contact data, private staging and personal records after account deletion without partner approval. Pseudonymous identifiers remain for referential integrity and deletion evidence. A shared-space erasure needs two distinct member approvals, immediate restriction and a 30-day delay. Recheck approvals before destroying shared content. No automatic conversion of privacy disputes into ordinary deletion. |
| D20 | Lost TOTP requires a valid authenticated session, password and unused recovery code. Each recovery proof is single use. No staff or email-only override. Without the required proof access stays denied to prevent account takeover. |
| D21 | No exceptional application-level access to private content, impersonation or download by administrators. Operations use narrowly scoped grants, identifiers, topic codes, totals and sanitized failures. This also applies to backup verification. |
| D22 | Sealing is final. No unilateral recall, content edits or early reveal. Account and privacy restrictions take precedence over opening and notification. This preserves the sealed recipient boundary. |
| D23 | Historical QR elements resolve the same opaque reference through current eligibility. Revocation, deletion or loss of membership denies resolution. Never infer or restore a previous destination from a snapshot. Printed or downloaded copies cannot be recalled. |
| D24 | Keep encrypted backup sets for 30 days by default, configurable from 1 to 365 days. Defer retirement during verification, then durably mark the set retired before deletion. The default limits retention of removed content to one ordinary recovery window. Verification never publishes restored content. Freeze every space, disable sessions and jobs, clear mail and close challenges in the isolated copy. A backup cannot override a later restriction. |
| D25 | Keep ordinary shared activity for 365 days and security or administrative audit for 730 days by default. This preserves a year of history and a longer investigation window. Preserve restricted-space evidence and erasure tombstones. Keep daily storage totals for 90 days. Expire proposal and import previews after 24 hours. |
| D26 | Preserve published and draft revisions with the book, including the recovery window. Permanent book or space removal purges revisions. A prior revision never restores media rights. Independent copies must remain subject to current access. |
| D27 | Reverse only the importing user's successful, unchanged memory creations through ordinary soft deletion. References, interactions, changed versions or current ineligibility prevent removal. Keep media as independent library items, including reused files. A new authorized request can address conflicts after dependencies are resolved. |

## Operational release gates

Publish only authorized catalog labels and artwork. Before release, validate provider configuration, TLS, secret and key custody, encrypted storage, recovery objectives, residency, rights, font embedding and codecs in the destination environment. Production deployment remains out of scope.
