# MSN Messenger Reborn 2005

A new Windows chat application inspired by the look and feel of MSN Messenger 7.5 (2005). Independent project; not affiliated with or endorsed by Microsoft.

## Current status

The clean rebuild is underway on branch `rebuild-v1`. The WPF desktop shell, account API, authenticated contacts/contact requests, SignalR presence and one-to-one SignalR messaging are implemented. Private messages are stored in SQLite, loaded as conversation history and acknowledged as delivered. The Windows build and two automated server integration tests pass, including a SignalR message round-trip and delivery acknowledgement. A real two-PC/two-account desktop test is still outstanding; file transfer and end-to-end encryption are not implemented yet.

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
- `GET /api/contacts` — authenticated contact list with live presence status
- `GET /api/contact-requests` — authenticated incoming requests
- `POST /api/contact-requests` — JSON: `{ "email": "contact@example.com" }`
- `POST /api/contact-requests/{requestId}/respond` — JSON: `{ "accept": true }` or `{ "accept": false }`
- `GET /api/conversations/{contactId}/messages` — authenticated history (latest 100)
- SignalR `/hubs/presence` — authenticated presence connection
- SignalR `/hubs/chat` — authenticated private messages; send via `SendPrivateMessage(recipientUserId, body)` and acknowledge with `AcknowledgeDelivered(messageId)`
- `GET /health` — health check

Passwords must be 12–128 characters. Session tokens are random, expire after 24 hours, and only their SHA-256 hashes are stored. Authentication endpoints have a basic per-process rate limit. Configure the SQLite file with `MESSENGER_DB_PATH`; otherwise it is created under the server content directory's `data` folder.

Automated integration tests run in Windows CI: account/contact flow and SignalR private-message delivery/acknowledgement. This is still an early development API, not a production-ready public authentication service. Before public deployment it still needs HTTPS/reverse-proxy configuration, distributed rate limiting, email verification, password reset, session/device management, monitoring and security review. Do not expose it directly to the internet yet.

See [docs/REBUILD-PLAN.md](docs/REBUILD-PLAN.md) for milestones and security gates.
