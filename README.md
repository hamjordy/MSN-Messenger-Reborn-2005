# MSN Messenger Reborn 2005

A new Windows chat application inspired by the look and feel of MSN Messenger 7.5 (2005). Independent project; not affiliated with or endorsed by Microsoft.

## Current status

The clean rebuild is underway on branch `rebuild-v1`, proposed through [PR #2](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/pull/2). The WPF desktop shell, account registration/login, contacts, SignalR presence, private chat and group-chat foundation are implemented. Private and group messages are persisted; the client supports attachment upload/download, realtime attachment notifications and attachment history. Uploads are limited to 10 MB, filenames are sanitized, files are stored outside `wwwroot`, and server-side authorization checks protect access.

Profile display name and personal-message editing persist in SQLite and sync to connected contacts. Avatar upload/read is implemented with authenticated PNG/JPEG validation, actual image decoding, dimension/pixel limits and normalized re-encoding; owner and accepted-contact access is covered by integration tests. The contact list shows unread private-message counts and plays a Windows notification sound for incoming messages while the main window is open.

The latest verified Windows CI run [51552259016](https://github.com/hamjordy/MSN-Messenger-Reborn-2005/actions/runs/51552259016) built the WPF client and server with 0 warnings and 0 errors and passed all 9 server integration tests. This is not a live test across two separate Windows PCs. A private-chat E2EE downgrade guard is now implemented: both participants must opt in before legacy plaintext sends, history and private attachments are blocked. This is not cryptographic encryption. Matrix SDK integration, encrypted group chat/attachments, offline delivery guarantees, group administration, installer, production hardening and independent security review remain outstanding.

## Stack

- Windows client: WPF / .NET 10
- Backend: ASP.NET Core / .NET 10
- Account storage: SQLite
- Password hashing: ASP.NET Core Identity PasswordHasher
- Realtime transport: SignalR
- E2EE: private-chat mutual-intent downgrade guard implemented; actual Matrix Rust SDK encryption is not integrated and is not security-approved

## Account API preview

Run the server with the .NET 10 SDK:

```powershell
dotnet restore server/MessengerReborn.Server/MessengerReborn.Server.csproj
dotnet build server/MessengerReborn.Server/MessengerReborn.Server.csproj --configuration Release
dotnet run --project server/MessengerReborn.Server
```

Endpoints:

- `POST /api/auth/register` — JSON: `{ "email": "...", "displayName": "...", "password": "..." }`
- `POST /api/auth/login` — JSON: `{ "email": "...", "password": "..." }`
- `GET /api/auth/me` — requires `Authorization: Bearer <token>`
- `POST /api/auth/logout` — requires `Authorization: Bearer <token>`
- `GET /api/profile` and `PUT /api/profile` — authenticated profile read/update
- `PUT /api/profile/avatar` and `GET /api/profile/avatar` — authenticated PNG/JPEG avatar upload/read (max 256 KB; decoded, pixel-limited and re-encoded)
- `GET /api/contacts/{contactId}/avatar` — avatar of an accepted contact only
- `GET /api/contacts` — authenticated contact list with live presence status and personal messages
- `GET /api/contact-requests` — authenticated incoming requests
- `POST /api/contact-requests` — JSON: `{ "email": "contact@example.com" }`
- `POST /api/contact-requests/{requestId}/respond` — JSON: `{ "accept": true }` or `{ "accept": false }`
- `GET /api/conversations/{contactId}/messages` — authenticated history (latest 100; returns 409 once both participants require E2EE)\n- `GET /api/conversations/{contactId}/e2ee` and `POST /api/conversations/{contactId}/e2ee/require` — inspect/set irreversible per-user intent; legacy private transport is blocked when both parties require E2EE
- `POST /api/files/private/{recipientId}` and `GET /api/files/{fileId}` — authenticated private file transfer (10 MB max)
- `GET /api/conversations/{contactId}/attachments` — authorized private attachment history (latest 100)
- SignalR `/hubs/presence` — authenticated presence connection
- SignalR `/hubs/chat` — authenticated private messages; send via `SendPrivateMessage(recipientUserId, body)` and acknowledge with `AcknowledgeDelivered(messageId)`
- `POST /api/groups` and `GET /api/groups` — create/list groups
- `GET /api/groups/{groupId}/messages` — authenticated group history (latest 100)
- `POST /api/files/group/{groupId}` and `GET /api/groups/{groupId}/attachments` — member-only group file upload/history
- SignalR `/hubs/groups` — authenticated group messaging; call `JoinGroup(groupId)` then `SendGroupMessage(groupId, body)`
- `GET /health` — health check

Passwords must be 12–128 characters. Session tokens are random, expire after 24 hours, and only their SHA-256 hashes are stored. Authentication endpoints have a basic per-process rate limit. Configure the SQLite file with `MESSENGER_DB_PATH`; otherwise it is created under the server content directory's `data` folder.

Automated Windows CI builds the client/server and runs nine server integration tests covering account/contact flow, private and group messaging, attachment authorization/realtime/history, and avatar validation/access control. This is still an early development API, not a production-ready public authentication service. Before public deployment it still needs HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password reset, session/device management, monitoring and security review. Do not expose it directly to the internet yet.

See [docs/REBUILD-PLAN.md](docs/REBUILD-PLAN.md) for milestones and security gates.
