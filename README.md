# AntennaLive

Logiciel studio pour l'animation radio en direct (Windows 11) : deux lecteurs A/B et conducteur, cart wall de jingles/beds/effets, cartoucheur multi-sorties piloté au fader de la **Behringer X32**, reprise/rendu d'antenne avec le H24 **AzuraCast**, et source d'automation pour **OnAir-Desk**.

> Étape 00a en développement. La fenêtre WPF démarre hors ligne. Le moteur audio, la base et les intégrations restent à développer.

## Documentation
| Doc | Contenu |
|---|---|
| [ROADMAP](docs/ROADMAP.md) | Lots MVP → V1 → V2 et ordre de dev |
| [ARCHITECTURE](docs/ARCHITECTURE.md) | Solution .NET, moteur audio, modèle de données |
| [UI](docs/UI.md) | Disposition des 3 zones d'écran (d'après la maquette) |
| [INTEGRATIONS](docs/INTEGRATIONS.md) | X32 (OSC), AzuraCast (API), OnAir-Desk |
| [DECISIONS](docs/DECISIONS.md) | Choix techniques (ADR) et questions ouvertes |
| [GLOSSARY](docs/GLOSSARY.md) | Vocabulaire radio |
| [Backlog](docs/features/README.md) | 178 fonctionnalités par module (ID, priorité, complexité) |

## Prérequis dev
Windows 11, SDK .NET 10, Visual Studio 2026 ou Rider. Aucun matériel audio requis pour cette étape.

## Démarrage local

Depuis la racine du dépôt sous Windows

```powershell
dotnet build
dotnet test
dotnet format --verify-no-changes
dotnet run --project src/AntennaLive.App
```

Les journaux Serilog sont écrits dans `%ProgramData%\AntennaLive\logs` (rotation quotidienne ou à 10 Mo, 14 fichiers conservés). Le compte doit pouvoir écrire dans ce dossier. Le service DPAPI utilise le compte Windows courant. Aucun serveur réseau ne démarre.

Les tests xUnit vérifient le démarrage de l’hôte, la journalisation et la protection des secrets. Le contrôle GitHub Actions utilise Windows et .NET 10.

## Licence
À définir (INS-12).
