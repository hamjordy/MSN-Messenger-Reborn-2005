# Rebuild plan

The rebuild is developed on branch `rebuild-v1`; changes are proposed through [PR #2](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/pull/2). The default `main` branch remains separate until review/merge.

## Milestones

1. Windows/.NET solution foundation — complete.
2. Classic MSN-inspired desktop shell — complete; the initial demo contact data is local preview data.
3. Account API preview — implemented; registration, login, password hashing, sessions and SQLite storage.
4. Client sign-in and account creation — implemented.
5. Contacts and contact requests — implemented.
6. Realtime presence — implemented for a single server process.
7. One-to-one private chat — implemented and covered by integration tests.
8. Group chat foundation — implemented and covered by integration tests; membership administration remains incomplete.
9. Attachments and file transfer — implemented in client and server; authorization and transfer paths covered by integration tests.
10. Profile and notification foundation — display name, personal message, avatar upload, unread counts and incoming-message sound implemented; notification preferences and complete offline UX remain.
11. End-to-end encryption protocol integration and device verification — not implemented. Matrix Rust SDK is the selected prototype direction, not a production approval.
12. Release hardening, installer, multi-device tests and independent security review — not complete.
13. Offline/reconnect reliability and group administration — next implementation focus.

## Verified status (24 December 2026)

The latest successful Windows GitHub Actions run for commit `15d5d93dc69529b4a485ab17f47b650ab7992a75` is [run 51552259016](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/actions/runs/51552259016). It built the WPF client and ASP.NET Core server with 0 warnings and 0 errors, and ran nine server integration tests: 9 passed, 0 failed, 0 skipped. The workflow's repository scaffold check also passed. This is CI verification, not a live test between two separately installed Windows PCs.

### Implemented functionality

- WPF desktop client with an MSN Messenger 7.5-inspired contact list and sign-in/register flow.
- SQLite-backed account registration/login, password hashing, bearer sessions and logout.
- Contact requests, accepted contacts and realtime presence (single server process).
- Private SignalR messaging with persisted history and delivery acknowledgement.
- Group creation, membership checks, group history and realtime group messaging.
- Private and group file attachments: upload, download, realtime notification and attachment history.
- Upload limit of 10 MB, generated opaque storage names, sanitized display filenames, storage outside `wwwroot`, and authorization checks for private/group access.
- Profile display-name and personal-message editing, SQLite persistence and realtime profile updates.
- Avatar upload/read: authenticated PNG/JPEG upload, 256 KB cap, actual image decode, dimension/pixel limits, format verification and normalized re-encoding; own-avatar and accepted-contact retrieval.
- Unread private-message indicators and incoming-message sound while the main window is open.

## Remaining red items and acceptance gates

### Phase 10 — profile, notifications and offline experience

- Profile display name and personal message — implemented and persisted.
- Avatar upload and retrieval — implemented; three endpoint integration tests cover owner/contact access, invalid/oversized images, and authentication/no-avatar behavior.
- Unread private-message count and Windows notification sound — implemented in the WPF client; no dedicated automated WPF UI test yet.
- Notification preferences and configurable sound — not implemented.
- Reconnect/offline-history behavior with clear sent/delivered/read semantics — incomplete. History is loaded when a conversation opens, but there is no guaranteed offline push queue or complete read-receipt system.

### Phase 11 — end-to-end encryption

No E2EE is currently implemented. A draft architecture decision selects the Matrix Rust SDK as the prototype direction, but no bridge or homeserver is connected. HTTPS protects transport to the server, but the server can currently read message and attachment contents. A prior ECDSA message-signature design from the older v0.12 line proves message origin/integrity; it does not hide content and is not E2EE.

Do not invent a custom cryptographic protocol or silently fall back to plaintext. Before marking E2EE green, tests must demonstrate:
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

### Phase 13 — next implementation focus

- Define reliable reconnect states and prevent duplicate message sends after reconnect.
- Add server-side offline delivery semantics and explicit sent/delivered/read states.
- Add automated tests for reconnect, history ordering, duplicate prevention and authorization after reconnect.
- Add group member administration with owner/admin authorization and membership-change tests.

## Current limitations

- The API is an early development preview, not safe to expose directly to the public internet.
- Presence is in memory and scoped to one server process.
- Opening/reopening a conversation retrieves stored history; there is no guaranteed push queue or complete read-receipt system.
- Group membership is currently set at creation; administration actions are not implemented.
- Files and messages are not end-to-end encrypted. Use HTTPS in any deployment.
- No installer or production release has been verified.
- CI does not prove a live two-PC Windows deployment or test the WPF UI interactively.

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
