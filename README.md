# MSN Messenger Reborn 2005

A new Windows chat application inspired by the look and feel of MSN Messenger 7.5 (2005). Independent project; not affiliated with or endorsed by Microsoft.

## Current status

The clean rebuild is underway on branch `rebuild-v1`. The WPF desktop shell, account API, authenticated contacts/contact requests and SignalR presence are implemented. Phase 7 adds one-to-one SignalR messaging, SQLite message history and retrieval of queued messages when a recipient opens a conversation. Windows CI compilation is still being verified; live two-account testing, robust delivery receipts, file transfer and end-to-end encryption remain outstanding.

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
- `GET /api/contacts` — authenticated contact list (presence currently reports offline)
- `GET /api/contact-requests` — authenticated incoming requests
- `POST /api/contact-requests` — JSON: `{ "email": "contact@example.com" }`
- `POST /api/contact-requests/{requestId}/respond` — JSON: `{ "accept": true }` or `{ "accept": false }`
- `GET /api/conversations/{contactId}/messages` — authenticated history (latest 100)
- SignalR `/hubs/presence` — authenticated presence connection
- SignalR `/hubs/chat` — authenticated private messages; send via `SendPrivateMessage(recipientUserId, body)`
- `GET /health` — health check

Passwords must be 12–128 characters. Session tokens are random, expire after 24 hours, and only their SHA-256 hashes are stored. Authentication endpoints have a basic per-process rate limit. Configure the SQLite file with `MESSENGER_DB_PATH`; otherwise it is created under the server content directory's `data` folder.

This is an early development API, not a production-ready public authentication service. Before public deployment it still needs HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password reset, session/device management, monitoring and security review. Do not expose it directly to the internet yet.

See [docs/REBUILD-PLAN.md](docs/REBUILD-PLAN.md) for milestones and security gates.
