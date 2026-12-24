# E2EE architecture and implementation status

Date: 24 December 2026  
Status: **PARTIAL FAIL-CLOSED GUARD IMPLEMENTED; CRYPTOGRAPHIC E2EE NOT IMPLEMENTED.**

## Selected cryptographic implementation

Use the maintained Matrix Rust SDK as the cryptographic and Matrix client core, embedded behind a narrow native bridge for the existing WPF/.NET client. Do not write a custom cryptographic protocol.

The upstream SDK documents E2EE support, persistent SQLite-backed crypto state, device identities and interactive verification. The encryption module is a feature-gated part of the SDK; persistent storage must be configured or encrypted state will not survive restarts. The SDK's room encryption encrypts events for individual room devices so the homeserver cannot read message content. Use the current stable SDK release at implementation time and review its release notes and advisories before pinning dependencies.

References:
- Matrix Rust SDK repository and project structure: https://github.com/matrix-org/matrix-rust-sdk
- Encryption and device verification documentation: https://matrix-org.github.io/matrix-rust-sdk/matrix_sdk/encryption/index.html
- Client storage and feature flags: https://matrix-org.github.io/matrix-rust-sdk/matrix_sdk/index.html
- Recent SDK architecture update (11 December 2026): https://engineering.element.io/posts/whats-new-in-the-matrix-rust-sdk

## Current implementation in this branch

A server-side, opt-in fail-closed guard has been added for **one-to-one conversations only**:

- `POST /api/conversations/{contactId}/e2ee/require` records the authenticated user's irreversible intent to require E2EE.
- `GET /api/conversations/{contactId}/e2ee` reports both parties' intent.
- The legacy private SignalR message send is rejected once both parties have opted in.
- Plaintext private message history is no longer returned after both parties opt in.
- Legacy private file upload, attachment-history retrieval, download and realtime attachment sharing are blocked after both parties opt in.
- One party opting in does not lock the other party out; enforcement starts only after mutual intent.
- There is no API to revoke intent or silently downgrade the conversation.

This is a downgrade-prevention guard, **not encryption**. No ciphertext is being produced by the current WPF client. The Matrix SDK is not yet linked or called.

## Required architecture

- Each Windows installation owns a distinct Matrix device identity.
- Device keys and crypto state use the SDK's persistent SQLite store; local secret material is protected with Windows DPAPI where appropriate.
- The WPF application talks to the local Rust bridge over a restricted local IPC channel. Private keys and plaintext crypto stores never go to the legacy ASP.NET server.
- Private chats and groups map to Matrix rooms; the Matrix homeserver stores and relays encrypted room events.
- Attachments are encrypted client-side before upload; only ciphertext and opaque metadata reach the homeserver.
- The legacy ASP.NET message/file routes are prohibited for every conversation marked E2EE-required.

## Fail-closed rules

- An E2EE-required conversation cannot send or receive through legacy plaintext SignalR or legacy plaintext attachment routes.
- If crypto initialization, encryption, decryption, device trust or verification fails, sending is blocked. No plaintext fallback.
- New devices, trust reset and device removal require explicit user confirmation.
- Logs, crash reports and telemetry must never include plaintext, keys, recovery secrets or decrypted attachment bytes.
- Do not display a verified/secure badge unless device/user trust has actually been established through the Matrix verification flow.

## Acceptance tests before E2EE can be marked green

1. Two independently registered accounts on separate Windows installations establish unique device identities.
2. Private messages are encrypted before leaving the sender and decrypted only on a trusted recipient device.
3. Offline delivery works after client restart with persistent crypto state.
4. Encrypted group messages remain unreadable to the homeserver; membership changes and room-key rotation are tested.
5. Attachments are encrypted client-side and remain ciphertext on the homeserver.
6. Tampered events are rejected; unknown/unverified device policy is enforced.
7. Packet/server-storage inspection confirms no plaintext message or attachment content is present.
8. Legacy SignalR, plaintext history and legacy attachment routes cannot be used to downgrade E2EE-required private conversations.
9. The WPF client has clear states for unverified, verified, waiting-for-keys and encryption failure.
10. Independent security review and dependency advisory review completed.

## Remaining red work

- **No Matrix homeserver configured or deployed.**
- **No Rust bridge or Matrix SDK dependency integrated into the application.**
- No Matrix login/device lifecycle, verification UI, encrypted room or encrypted attachment pipeline.
- The current fail-closed guard covers private one-to-one conversations only. Group chat and group attachments still use the legacy plaintext implementation and must not be described as E2EE.
- No two-PC end-to-end cryptographic test or security audit.

The E2EE feature remains **RED** until the full acceptance criteria pass. The private-chat guard is a useful security boundary, but does not make message content confidential.
