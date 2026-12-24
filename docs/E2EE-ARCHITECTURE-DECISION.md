# E2EE architecture decision (draft)

Date: 24 December 2026  
Status: selected direction for a prototype; NOT implemented and NOT security-approved.

## Decision

Keep the existing WPF/.NET client as the user interface, but prototype Matrix as the encrypted messaging transport and homeserver protocol. Prefer the maintained Matrix Rust SDK (matrix-sdk / matrix-sdk-crypto) behind a small local native bridge for the Windows client. Do not write a new cryptographic protocol.

The Matrix Rust SDK project describes itself as production-ready and provides E2EE, device identity, verification and persistent SQLite-backed crypto state. Its encryption documentation explains that encrypted-room events are encrypted for room devices so the homeserver cannot read their message contents. The Matrix JavaScript SDK is also maintained and supports the Rust crypto implementation through WebAssembly, but its documented Node.js default crypto store is in-memory unless a persistent store is supplied. For a native WPF desktop client, the Rust SDK with SQLite persistence is therefore the preferred prototype candidate, subject to a build and licensing review.

## Required architecture

- Each Windows installation owns a distinct Matrix device identity.
- Device keys and crypto state are stored locally in a per-user SQLite store, protected with Windows DPAPI for local secrets.
- The WPF application talks to the local crypto bridge over a restricted local IPC channel; no private key or plaintext crypto store is sent to the legacy ASP.NET server.
- Matrix homeserver handles encrypted room events and encrypted media only.
- Private chats and groups map to Matrix rooms; group membership changes trigger the protocol's room-key rotation behavior.
- Attachments are encrypted client-side before upload; only encrypted media reaches the homeserver.
- The legacy ASP.NET message endpoints must not be used for conversations marked as E2EE-required.

## Fail-closed rules

- An E2EE-required conversation cannot send or receive through the existing plaintext SignalR endpoints.
- If device verification, key backup/recovery, crypto initialization or encryption fails, sending is blocked with a clear error. No plaintext fallback.
- Device removal, trust reset and new-device verification require explicit user confirmation.
- Logs, crash reports and telemetry must never include plaintext, keys, recovery secrets or decrypted attachment bytes.

## Acceptance tests before E2EE can be marked green

1. Two independently registered accounts on separate Windows installations establish and verify device identities.
2. Private messages are encrypted before leaving the sender and decrypted only on a verified recipient device.
3. Offline delivery works after client restart using persistent crypto state.
4. Encrypted group messages remain unreadable to the homeserver; membership changes are tested.
5. Attachments are encrypted client-side and remain ciphertext on the homeserver.
6. Tampered events are rejected; unknown/unverified device policy is enforced.
7. Packet/server-storage inspection confirms no plaintext message or attachment content is present.
8. No downgrade path exists from E2EE-required conversations to the legacy SignalR plaintext transport.

## Not done yet

This decision is not an E2EE implementation. No Matrix homeserver, native bridge, device verification UI, encrypted room, encrypted attachment pipeline or security audit is included in this commit. The feature remains RED until the acceptance tests above pass.

## References

- Matrix Rust SDK: https://github.com/matrix-org/matrix-rust-sdk
- Matrix Rust SDK encryption module: https://docs.rs/matrix-sdk/latest/matrix_sdk/encryption/
- Matrix JavaScript SDK E2EE notes: https://github.com/matrix-org/matrix-js-sdk
