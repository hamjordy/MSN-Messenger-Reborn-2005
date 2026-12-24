# MSN Messenger Reborn 2005

Een zelfstandige Windows-chatapp geïnspireerd op de gebruikerservaring van MSN Messenger 7.5 (2005). Dit project is niet verbonden aan of goedgekeurd door Microsoft.

## Projectstatus

**Repository gestart; applicatiebroncode moet nog worden geïmporteerd.** De eerder gemaakte v0.12-zip is niet beschikbaar in deze werksessie. Daarom staat de client/servercode hier nog niet en wordt geen werkende release geclaimd.

## Beoogde architectuur

- Windows-client: WPF / .NET
- Backend: ASP.NET Core SignalR
- Opslag: SQLite
- Beveiliging: veilige wachtwoordopslag, sessiebeheer, autorisatie en rate limiting
- Beoogd: end-to-end-versleutelde privé- en groepsgesprekken en bijlagen

## Ontwikkelen

1. Installeer de actuele .NET SDK die bij de projectbestanden hoort.
2. Open `MessengerReborn.sln` zodra de applicatiebroncode is toegevoegd.
3. Bouw en test eerst lokaal op Windows.

## Beveiligingsstatus

De eerdere v0.12-architectuur gebruikte apparaatgebonden ECDSA-handtekeningen voor integriteit, maar dat is **geen** end-to-end-encryptie. Een server die berichtinhoud kan lezen, voldoet niet aan E2EE. Zie [SECURITY.md](SECURITY.md).

## Bijdragen

Gebruik Issues voor bugs en featureverzoeken. Voeg geen wachtwoorden, tokens, privésleutels of echte gebruikersgegevens toe aan issues of commits.
