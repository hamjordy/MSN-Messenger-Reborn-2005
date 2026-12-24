# MSN Messenger Reborn 2005

A new Windows chat application inspired by the look and feel of MSN Messenger 7.5 (2005). Independent project; not affiliated with or endorsed by Microsoft.

## Current status

The clean rebuild is underway on branch `rebuild-v1`. The first source scaffold contains a WPF desktop shell and an ASP.NET Core health endpoint. Login, contacts, realtime chat, persistence and encryption are not implemented yet.

## Stack

- Windows client: WPF / .NET 10
- Backend: ASP.NET Core / .NET 10
- Planned realtime transport: SignalR
- Planned persistence: SQLite
- E2EE: protocol-based integration, not custom cryptography

## Build

On Windows with the .NET 10 SDK:

```powershell
dotnet restore server/MessengerReborn.Server/MessengerReborn.Server.csproj
dotnet build server/MessengerReborn.Server/MessengerReborn.Server.csproj --configuration Release
dotnet run --project server/MessengerReborn.Server
```

The WPF client must be built on Windows:

```powershell
dotnet restore src/MessengerReborn.Client/MessengerReborn.Client.csproj
dotnet build src/MessengerReborn.Client/MessengerReborn.Client.csproj --configuration Release
```

The server's `/health` endpoint is the first smoke-test target. The client is currently a UI shell only.

See [docs/REBUILD-PLAN.md](docs/REBUILD-PLAN.md) for milestones and security gates.
