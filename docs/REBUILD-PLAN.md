# MSN Messenger Reborn 2005 — rebuild plan

We are rebuilding the application in the existing repository. The historical v0.12 archive is a reference only; its source is not being represented as recovered.

## Architecture decisions

- Windows desktop: WPF on .NET 10 LTS.
- Backend: ASP.NET Core.
- Realtime transport: SignalR, added only after authenticated identity and authorization are in place.
- Persistence: SQLite with migrations.
- Security: password hashing, revocable sessions, rate limits, device trust and audited authorization.
- E2EE: a separately verified protocol/SDK integration. ECDSA signatures alone are not encryption. No plaintext fallback for chats marked as encrypted.

## Delivery phases

1. Repository and build foundation; first WPF shell and API health endpoint.
2. MSN-inspired UI: profile, presence selector, contact groups, conversation windows.
3. Accounts: registration, login, password reset/change, secure sessions.
4. Contacts: requests, accept/reject, block/unblock, groups and presence.
5. One-to-one messaging: SignalR, delivery states, offline queue and history.
6. Classic features: personal message, nudges, emoticons, sounds and notifications.
7. Attachments: authorized upload/download, size limits and malware-safe handling.
8. E2EE design and implementation with device verification, encrypted DMs/groups and attachments.
9. Server hardening, observability, backups and abuse controls.
10. Automated tests, two-account integration tests and Windows validation.
11. Installer, signing strategy, update mechanism and packaging.
12. Release candidate and security review.

## Current honest status

Phase 1 is scaffolded in source. It is not yet a complete chat application. No Windows build or runtime test is claimed by this commit.
