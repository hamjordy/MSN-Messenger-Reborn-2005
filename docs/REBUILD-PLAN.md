# Rebuild plan

## Milestones

1. Windows/.NET solution foundation — complete; Windows CI build passed.
2. Classic MSN-inspired desktop shell — complete; Windows CI build passed.
3. Account API preview — implemented on `rebuild-v1`; Windows CI result pending.
4. Client sign-in and account creation screens — next.
5. Contacts, requests, presence and blocking — API preview underway.
6. One-to-one realtime messaging and delivery state.
7. Groups and group administration.
8. Attachments and safe file transfer.
9. Profiles, avatars, notifications and offline messages.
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

The server now exposes authenticated contact-list and incoming-request endpoints, allows sending a request by account email, and allows the recipient to accept or decline. Acceptance creates a symmetric contact relationship in SQLite. Contact list presence is deliberately reported as offline until the realtime presence service is implemented. The WPF contacts screen now loads the authenticated server contact list, can send contact requests by email, and prompts to accept or decline incoming requests. The Windows CI build passes. Automated endpoint/integration tests and live two-account testing remain outstanding.
