# Rebuild plan

The rebuild is developed on branch `rebuild-v1`. The current checkpoint is phase 7: one-to-one private chat.

## Milestones

1. Windows/.NET solution foundation — complete; Windows CI build passed.
2. Classic MSN-inspired desktop shell — complete; Windows CI build passed.
3. Account API preview — implemented; registration, login, sessions and SQLite storage.
4. Client sign-in and account creation — implemented and connected to the account API.
5. Contacts and contact requests — implemented; authenticated requests and symmetric accepted contacts.
6. Realtime presence — implemented with SignalR and multi-connection tracking in one server process.
7. One-to-one private chat — implementation and automated integration tests green; real two-PC desktop test still required.
8. Groups and group administration.
9. Attachments and safe file transfer.
10. Profiles, avatars, notifications and offline-message UX.
11. End-to-end encryption protocol integration and device verification.
12. Release hardening, installer, multi-device tests and independent security review.

## Phase 7 — verified scope

- The WPF client opens a dedicated conversation window and connects to the authenticated SignalR chat hub.
- Messages are accepted only between approved contacts and limited to 4,000 characters.
- Messages are stored in SQLite and broadcast to connected recipient sessions.
- The latest 100 messages can be loaded from conversation history.
- Incoming messages can be acknowledged; the server stores a delivery timestamp.
- The client fetches history after establishing the live connection and refreshes history after reconnecting, avoiding a startup gap and recovering messages missed during disconnection.
- Hub identity is stored in SignalR connection context, not a transient Hub instance field.
- Hub authentication accepts the bearer token in the Authorization header or SignalR access_token query parameter.

## Automated verification

Windows GitHub Actions currently builds the WPF client and ASP.NET Core server and runs two server integration tests:
1. Register two accounts, send and accept a contact request, verify the contacts list, verify empty conversation history and reject unauthenticated access.
2. Connect two authenticated SignalR clients, send a private message, verify it arrives at the recipient, acknowledge delivery and verify the persisted history has a delivery timestamp.

Latest verified checkpoint: Windows build succeeded and both integration tests passed (2 passed, 0 failed). This uses an in-memory TestServer integration environment; it is not a substitute for testing two installed Windows clients against a deployed server on separate devices.

## Known limitations and release gates

- Presence tracking is in memory and works only within one server instance; multi-instance deployments need shared presence/backplane infrastructure.
- Offline messages are recovered by fetching history when a conversation opens or reconnects. This is not yet a guaranteed push queue or a complete delivery/read receipt system.
- The chat currently transports plaintext. Message signing from the earlier v0.12 design is not end-to-end encryption.
- HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password recovery, monitoring, abuse controls and independent security review are still required before public deployment.
- File transfer, group chat and end-to-end encryption are not implemented in this rebuild checkpoint.

## Security rules

- Never store plaintext passwords or bearer tokens.
- Never describe message signatures as encryption.
- Do not silently downgrade conversations that require E2EE.
- Verify device identities and reject tampered encrypted payloads.
- Keep secrets and local databases out of source control.
