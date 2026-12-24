# Security policy

This project is under active development and is not ready for production use.

## Current security status

The initial rebuild scaffold does not yet include accounts, sessions, messaging or encryption. Do not use it to store or transmit private information.

## Required security gates

- Passwords must be stored using a modern password-hashing scheme with per-user salts and appropriate work factors.
- Sessions must be random, revocable, expiring and validated on every protected operation.
- Every contact, conversation and attachment operation must enforce server-side authorization.
- Apply rate limits and upload limits; never trust client-provided filenames or content types.
- E2EE must use a reviewed protocol/library with device verification and key-change warnings.
- Signatures provide authenticity/integrity properties; they do not hide message contents.
- Encrypted conversations must never silently downgrade to plaintext.

Report vulnerabilities privately to the repository owner. Do not include secrets, tokens, private keys or real user data in issues.
