# MSN Messenger Reborn 2005

A new Windows chat application inspired by the look and feel of MSN Messenger 7.5 (2005). Independent project; not affiliated with or endorsed by Microsoft.

## Current status

The clean rebuild is underway on branch `rebuild-v1`. The WPF desktop shell, accounts, contacts, SignalR presence, private chat and the first group-chat implementation are in place. Groups are stored in SQLite, membership is checked on the server, members can exchange live SignalR group messages, and the WPF client can create a group with an accepted contact and open its conversation. Windows CI builds the client/server and runs six automated integration tests covering accounts/contacts, private chat, group chat, private attachments and group attachments. The WPF private and group chat windows support attaching, receiving and saving files, and attachment history is restored when a conversation opens. Uploads are limited to 10 MB, filenames are sanitized, files are stored outside wwwroot, and failed database writes clean up the stored file. Profile display name and personal-message editing now persist in SQLite and sync to connected contacts. The contact list now shows unread private-message counts and plays a Windows notification sound for incoming messages while the main window is open. The client listens through an authenticated SignalR connection. Avatar upload/display, separate-PC live testing, group member administration and end-to-end encryption remain outstanding.

## Stack

- Windows client: WPF / .NET 10
- Backend: ASP.NET Core / .NET 10
- Account storage: SQLite
- Password hashing: ASP.NET Core Identity PasswordHasher
- Realtime transport: SignalR
- E2EE: protocol-based integration, not custom cryptography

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
- `GET /api/profile` and `PUT /api/profile` — authenticated profile read/update (display name and personal message)
- `PUT /api/profile/avatar` and `GET /api/profile/avatar` — authenticated PNG/JPEG avatar upload/read (max 256 KB; decoded, pixel-limited and re-encoded before storage)
- `GET /api/contacts/{contactId}/avatar` — avatar of an accepted contact only
- `GET /api/contacts` — authenticated contact list with live presence status and personal messages
- `GET /api/contact-requests` — authenticated incoming requests
- `POST /api/contact-requests` — JSON: `{ "email": "contact@example.com" }`
- `POST /api/contact-requests/{requestId}/respond` — JSON: `{ "accept": true }` or `{ "accept": false }`
- `GET /api/conversations/{contactId}/messages` — authenticated history (latest 100)
- `POST /api/files/private/{recipientId}` and `GET /api/files/{fileId}` — authenticated private file transfer (10 MB max)
- `GET /api/conversations/{contactId}/attachments` — authorized private attachment history (latest 100)
- SignalR `/hubs/presence` — authenticated presence connection
- SignalR `/hubs/chat` — authenticated private messages; send via `SendPrivateMessage(recipientUserId, body)` and acknowledge with `AcknowledgeDelivered(messageId)`
- `POST /api/groups` and `GET /api/groups` — create/list groups; request body includes `name` and `memberUserIds` (each must be an accepted contact)
- `GET /api/groups/{groupId}/messages` — authenticated group history (latest 100)
- `POST /api/files/group/{groupId}` and `GET /api/groups/{groupId}/attachments` — member-only group file upload/history
- SignalR `/hubs/groups` — authenticated group messaging; call `JoinGroup(groupId)` then `SendGroupMessage(groupId, body)`
- `GET /health` — health check

Passwords must be 12–128 characters. Session tokens are random, expire after 24 hours, and only their SHA-256 hashes are stored. Authentication endpoints have a basic per-process rate limit. Configure the SQLite file with `MESSENGER_DB_PATH`; otherwise it is created under the server content directory's `data` folder.

Automated integration tests run in Windows CI: account/contact flow, SignalR private-message delivery/acknowledgement, group membership/realtime delivery/history, private attachment authorization and group attachment realtime delivery/access control. This is still an early development API, not a production-ready public authentication service. Before public deployment it still needs HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password reset, session/device management, monitoring and security review. Do not expose it directly to the internet yet.

See [docs/REBUILD-PLAN.md](docs/REBUILD-PLAN.md) for milestones and security gates.
