# Rebuild plan

The rebuild is developed on branch `rebuild-v1`.

## Milestones

1. Windows/.NET solution foundation — complete.
2. Classic MSN-inspired desktop shell — complete.
3. Account API preview — implemented; registration, login, sessions and SQLite storage.
4. Client sign-in and account creation — implemented.
5. Contacts and contact requests — implemented; authenticated requests and symmetric accepted contacts.
6. Realtime presence — implemented with SignalR and multi-connection tracking in one server process.
7. One-to-one private chat — implementation and automated integration tests green.
8. Group chat foundation — implemented and automated integration test green; membership administration still incomplete.
9. Attachments and safe file transfer — API foundation implemented; desktop interaction and realtime attachment notifications remain.
10. Profiles, avatars, notifications and offline-message UX.
11. End-to-end encryption protocol integration and device verification.
12. Release hardening, installer, multi-device tests and independent security review.

## Phase 8 — verified scope

- Groups are stored in SQLite with a separate membership table and message history.
- An authenticated user can create a group with existing accepted contacts; the owner is automatically included.
- The server rejects creation if any invited member is not already an accepted contact.
- Authenticated users can list their groups and retrieve the latest 100 group messages; non-members cannot read group history.
- The SignalR group hub validates the user's membership before joining or sending messages.
- Group messages are limited to 4,000 characters, persisted in SQLite and broadcast to connected members.
- The WPF client offers a group creation action and a dedicated MSN-style group conversation window with history and automatic reconnect.

## Automated verification

Windows GitHub Actions builds the WPF client and ASP.NET Core server and runs three integration tests:
1. Register two accounts, accept a contact request, verify the contacts list and reject unauthenticated access.
2. Connect two authenticated SignalR clients, exchange a private message, acknowledge delivery and verify persisted history.
3. Create a group from accepted contacts, connect two members to the group hub, exchange a realtime message and verify group history.

The latest run for the group-chat implementation completed successfully: Windows build succeeded and all 3 integration tests passed (0 failed). Tests run against an in-memory TestServer; two separately installed Windows clients still need a real network test.

## Known limitations and release gates

- Group membership is currently set at creation. Adding/removing members, leaving/deleting groups, owner transfer and admin roles are not implemented yet.
- Presence tracking is in memory and works only within one server instance; multi-instance deployments need shared presence/backplane infrastructure.
- Offline messages are recovered by fetching history when a conversation opens or reconnects. This is not yet a guaranteed push queue or a complete delivery/read receipt system.
- Messages are currently plaintext in transit at the application layer; HTTPS is mandatory for deployment. No end-to-end encryption is implemented in this rebuild.
- HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password recovery, monitoring, abuse controls and independent security review remain required before public deployment.
- Group administration and end-to-end encryption remain outstanding.

## Security rules

- Never store plaintext passwords or bearer tokens.
- Never describe message signatures as encryption.
- Do not silently downgrade conversations that require E2EE.
- Verify device identities and reject tampered encrypted payloads.
- Keep secrets and local databases out of source control.

## Phase 9 — attachment API foundation

- Authenticated private uploads are allowed only between accepted contacts.
- Authenticated group uploads require current group membership.
- Downloads are restricted to the private conversation participants or current group members.
- Files are limited to 10 MB, stored under a generated opaque identifier outside `wwwroot`, and filenames are sanitized for Windows and Unix path separators.
- Upload routes enforce request/form size limits and remove partially stored files if metadata persistence fails.
- Private and group attachment metadata is persisted and exposed only to authorized conversation participants/group members.
- The WPF private and group chat windows support attach, realtime incoming attachment notifications, save/download and loading attachment history when a conversation opens.
- Automated tests cover private and group upload/download, realtime group sharing, history and rejection of unrelated/non-member access, plus the 10 MB size limit.

The automated Windows CI build and integration suite are the current verification gate. A real two-PC Windows test is still required. Files are not end-to-end encrypted; the server can read their contents and deployment must use HTTPS.
