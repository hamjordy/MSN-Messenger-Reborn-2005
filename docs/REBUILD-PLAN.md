# Rebuild plan

The rebuild is developed on branch `rebuild-v1`; changes are proposed through [PR #2](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/pull/2). The default `main` branch is kept separate until review/merge.

## Milestones

1. Windows/.NET solution foundation — complete.
2. Classic MSN-inspired desktop shell — complete; local preview data only.
3. Account API preview — implemented; registration, login, hashed passwords, sessions and SQLite storage.
4. Client sign-in and account creation — implemented.
5. Contacts and contact requests — implemented.
6. Realtime presence — implemented for a single server process.
7. One-to-one private chat — implemented and covered by integration tests.
8. Group chat foundation — implemented and covered by integration tests; membership administration remains incomplete.
9. Attachments and file transfer — implemented in the client and server; authorization and transfer paths covered by integration tests.
10. Profile editing and personal-message sync — first slice implemented; avatars, notification preferences and full offline UX remain.
11. End-to-end encryption protocol integration and device verification — not implemented. Architecture/protocol decision and security acceptance gates are required before enabling it.
12. Release hardening, installer, multi-device tests and independent security review — not complete.

## Verified status (24 December 2026)

The latest successful Windows GitHub Actions run for the phase 10 profile implementation is [run 51546463561](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/actions/runs/51546463561). It built the WPF client and ASP.NET Core server and ran six integration tests: 6 passed, 0 failed, 0 skipped. This is CI verification, not a live test between two separately installed Windows PCs.

### Implemented functionality

- WPF desktop client with an MSN Messenger 7.5-inspired contact list and sign-in/register flow.
- SQLite-backed account registration/login, password hashing, bearer sessions and logout.
- Contact requests, accepted contacts and realtime presence (single server process).
- Private SignalR messaging with persisted history and delivery acknowledgement.
- Group creation, membership checks, group history and realtime group messaging.
- Private and group file attachments: upload, download, realtime notification and attachment history.
- Upload limit of 10 MB, generated opaque storage names, sanitized display filenames, storage outside `wwwroot`, and authorization checks for private/group access.

## Remaining red items and acceptance gates

### Phase 10 — profile and offline experience

- Profile editing and synchronized display name/personal message — implemented with authenticated GET/PUT endpoints, SQLite persistence, contact-list profile data and realtime ProfileChanged events.
- Avatar upload — first implementation added: authenticated PNG/JPEG upload (256 KB cap), signature check, SQLite BLOB storage, own-avatar retrieval and accepted-contact-only retrieval. Image decoding/re-encoding and dedicated endpoint integration tests are still required before marking complete.
- Contact-list updates when a profile changes — realtime event implemented.
- Unread private-message count indicators and Windows notification sound — first client implementation added; no dedicated automated WPF test yet. Notification preferences remain outstanding.
- Reconnect/offline-history behavior with clear sent/delivered/read semantics.
- Profile update/persistence and validation integration test added; notification behavior currently has CI compile coverage only, while avatar validation, reconnect and multi-device tests remain.

### Phase 11 — end-to-end encryption

No E2EE is currently implemented. A draft architecture decision selects the Matrix Rust SDK as the prototype direction, but no bridge or homeserver is connected. HTTPS protects transport to the server, but the server can currently read message and attachment contents. A prior ECDSA message signature design (from the older v0.12 line) proves message origin/integrity; it does not hide content and is not E2EE.

Do not invent a custom cryptographic protocol or silently fall back to plaintext. Select and document a maintained protocol/SDK and licensing model first. Before marking E2EE green, tests must demonstrate:
- device identity verification and trust reset/recovery;
- encrypted one-to-one messages and offline delivery;
- encrypted group messages with membership-change handling;
- encrypted attachments and safe key handling;
- ciphertext-only storage/relay at the homeserver;
- tamper rejection and no plaintext downgrade for conversations requiring encryption.

### Phase 12 — release and real-world validation

- HTTPS/reverse-proxy deployment configuration and secure secrets.
- Email verification, password recovery, session/device management, distributed rate limiting, monitoring and abuse controls.
- Group administration (add/remove members, leave/delete, owner/admin roles).
- Shared presence/backplane if multiple server instances are supported.
- Installer, upgrade/uninstall behavior, backup/restore and clean-machine testing.
- Real network test with two separately installed Windows PCs and independent security review.

## Current limitations

- The API is an early development preview, not safe to expose directly to the public internet.
- Presence is in memory and scoped to one server process.
- Opening/reopening a conversation retrieves stored history; there is no guaranteed push queue or complete read-receipt system.
- Group membership is currently set at creation; administration actions are not implemented.
- Files and messages are not end-to-end encrypted. Use HTTPS in any deployment.
- No installer or production release has been verified.

## Security rules

- Never store plaintext passwords or bearer tokens.
- Never describe signatures as encryption.
- Never silently downgrade a conversation marked as requiring E2EE.
- Verify device identities and reject tampered encrypted payloads.
- Keep secrets, databases and uploaded files out of source control.
- Do not claim a release is ready based on CI alone.

## Phase 9 — attachment implementation details

- Private uploads are allowed only between accepted contacts.
- Group uploads require current group membership.
- Downloads and attachment history are restricted to the conversation participants or current group members.
- Files are limited to 10 MB and stored under generated opaque identifiers outside `wwwroot`.
- Filenames are sanitized; upload routes enforce request/form limits and remove partially stored files if metadata persistence fails.
- The WPF private and group chat windows support attach, realtime incoming attachment notifications, save/download and loading attachment history when a conversation opens.
- Automated tests cover private and group upload/download, realtime group sharing, history, unauthorized access and the file-size limit.
