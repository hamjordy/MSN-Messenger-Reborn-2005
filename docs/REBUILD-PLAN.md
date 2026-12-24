# Rebuild plan

## Milestones

1. Windows/.NET solution foundation — complete; Windows CI build passed.
2. Classic MSN-inspired desktop shell — complete; Windows CI build passed.
3. Account API preview — implemented on `rebuild-v1`; Windows CI result pending.
4. Client sign-in and account creation screens — next.
5. Contacts, requests, presence and blocking — API preview underway.
6. One-to-one realtime messaging and delivery state — implementation underway; SignalR private messages and SQLite history added, live two-account tests pending.
7. Groups and group administration.
8. Attachments and safe file transfer.
9. Profiles, avatars, notifications and offline message UX.
10. Local encrypted cache and device/session management.
11. End-to-end encryption protocol integration and device verification.
12. Release hardening, installer, two-device tests and security review.

## Milestone 3 scope

The backend now has SQLite-backed registration/login, Identity password hashing, opaque random bearer sessions (24-hour expiry; only token hashes are persisted), session lookup/revocation, input bounds and a basic in-process authentication rate limit.

This is a development preview, not production authentication. HTTPS deployment, email verification, recovery, distributed throttling, operational monitoring and independent security review remain release gates. No chat or E2EE is implied by this milestone.

## Security rules

- Never store plaintext passwords or bearer tokens.
- Never describe message signatures as encryption.
- Do not silently downgrade conversations that require E2EE.
- Verify device identities and reject tampered encrypted payloads.
- Keep secrets and local databases out of source control.


## Milestone 5 progress

The server exposes authenticated contact-list and incoming-request endpoints. Accepted requests create symmetric SQLite contact relationships. The WPF client loads contacts, sends requests and prompts to accept or decline. Presence uses an authenticated SignalR hub and tracks multiple connections per account in server memory. The Windows CI build passed for the preceding phase; automated endpoint/integration tests and live two-account testing remain outstanding.

## Milestone 6/7 progress

The server now has an authenticated SignalR chat hub. Private messages are accepted only between approved contacts, limited to 4,000 characters, persisted in SQLite and broadcast to connected recipient sessions. The client opens authenticated conversation windows, loads the latest 100 messages and receives live messages. If a recipient was offline, stored history is fetched when they open the conversation; this is not yet a full push/notification or guaranteed delivery-receipt system. Acknowledgement timestamps are stored when incoming messages are displayed. Windows CI compilation for this implementation is pending; live two-account testing, automated integration tests, robust delivery receipts and production deployment hardening remain required.
