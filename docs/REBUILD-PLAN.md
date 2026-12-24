# MSN Messenger Reborn 2005 — rebuild plan

1. Repository and build foundation — WPF shell, ASP.NET Core API and Windows CI.
2. Classic interface — profile, personal message, presence selector, searchable grouped contacts and conversation-window preview.
3. Accounts — registration, login, password change/reset and secure sessions.
4. Contacts — requests, accept/reject, block/unblock, groups and server-synced presence.
5. One-to-one messaging — authenticated SignalR, delivery states, offline queue and history.
6. Classic features — nudges, emoticons, sounds and desktop notifications.
7. Attachments — authorized upload/download, size limits and safe file handling.
8. E2EE — reviewed protocol integration, device verification, encrypted DMs/groups/attachments.
9. Server hardening, monitoring and backups.
10. Automated tests, two-account integration tests and Windows validation.
11. Installer, signing and update mechanism.
12. Release candidate and security review.

## Honest current status

Phases 1 and 2 have source code. Phase 2 contacts and chat windows currently use local preview data only. No account, network messaging, persistence or encryption is claimed.
