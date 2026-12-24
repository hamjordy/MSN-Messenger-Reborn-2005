# Security status and requirements

## Current status

The repository is currently a scaffold and contains no application implementation yet. Do not deploy it or treat it as production-ready.

The previously described v0.12 design used ECDSA signatures to authenticate message origin/integrity. Signatures do not hide message contents. If the server receives plaintext, the system is not end-to-end encrypted.

## Required security gates before an E2EE release

- Use a maintained, independently reviewed protocol/library; do not invent cryptographic primitives or a custom ratchet.
- Verify device identities and make key changes visible to users.
- Encrypt direct messages, group messages, offline queued payloads, and file attachments on the sending device.
- Ensure the server stores and relays ciphertext only for conversations marked as encrypted.
- Reject plaintext fallback for encrypted conversations.
- Authenticate and bind attachments to the conversation and message; validate size and content handling.
- Test multi-device identity, device revocation, key rotation, replay, tampering, offline delivery, group membership changes, and recovery.
- Review dependency provenance, licenses, and threat model before release.

## Reporting

Do not publish exploitable vulnerabilities, secrets, access tokens, private keys, or personal data in public issues. Contact the maintainers privately through GitHub's security reporting feature when enabled.
