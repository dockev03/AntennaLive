# CLAUDE.md — AntennaLive

Logiciel studio radio (direct) pour Windows : conducteur A/B, cart wall, cartoucheur, pilotage Behringer X32, liens AzuraCast et OnAir-Desk.

## Règles d'économie de contexte (prioritaires)
- Ne lis **que** le doc utile à la tâche. Carte :
  - Quoi construire → `docs/features/<module>.md` (index : `docs/features/README.md`)
  - Ordre / lot en cours → `docs/ROADMAP.md`
  - Structure du code, threads, données → `docs/ARCHITECTURE.md`
  - Écrans → `docs/UI.md` · Protocoles X32 / AzuraCast / OnAir-Desk → `docs/INTEGRATIONS.md`
  - Choix déjà tranchés → `docs/DECISIONS.md` · Vocabulaire radio → `docs/GLOSSARY.md`
- Ne relis pas les sources (xlsx / pdf) : les docs les remplacent.
- Cite les fonctionnalités par ID (`CON-05`) dans commits, code et PR.
- Pas de récap long en fin de tâche : liste des fichiers modifiés + ce qui reste.

## Stack
.NET 10 (C#), WPF + CommunityToolkit.Mvvm, NAudio (ASIO, WASAPI secours), SQLite (WAL) via Microsoft.Data.Sqlite + Dapper, Serilog, xUnit. Windows 11 Pro x64.

## Règles non négociables
1. **L'antenne d'abord** : rien dans l'UI, le réseau ou la base ne doit bloquer ou faire tousser le moteur audio (thread dédié, aucune alloc / IO / lock long dans le callback audio).
2. **Intégrations optionnelles** : X32, AzuraCast, OnAir-Desk peuvent être absents ou tomber → dégradation silencieuse + voyant d'état, jamais d'exception remontée à l'antenne.
3. Toute intégration matérielle a un **simulateur** (X32-05, OAD-15) utilisé par les tests.
4. Secrets (jetons API) chiffrés DPAPI, jamais en clair ni commités.
5. Textes UI en français (ressources `.resx`, prêt pour FR/EN PER-09).

## Conventions
- Projets `AntennaLive.<Couche>` (voir ARCHITECTURE). `Core` sans dépendance UI/IO.
- Nullable activé, warnings = erreurs, `async` de bout en bout hors moteur audio.
- Temps : `TimeSpan` / ticks d'échantillons, jamais de `double` secondes dans le domaine. Horloge injectée (`IClock`) pour tester heures fixes / backtiming.
- Tests : `dotnet test` doit passer avant commit. Un test par règle métier de timing.
- Branches `feat/<ID>-slug`, commits `feat(CON-05): …` (Conventional Commits).

## Commandes
```bash
dotnet build AntennaLive.sln -c Debug
dotnet test
dotnet run --project src/AntennaLive.App
```
