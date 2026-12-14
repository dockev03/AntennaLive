# AntennaLive

Logiciel studio pour l'animation radio en direct (Windows 11) : deux lecteurs A/B et conducteur, cart wall de jingles/beds/effets, cartoucheur multi-sorties piloté au fader de la **Behringer X32**, reprise/rendu d'antenne avec le H24 **AzuraCast**, et source d'automation pour **OnAir-Desk**.

> Statut : préparation — aucun code encore. Périmètre figé dans `docs/features/`.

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
Windows 11, SDK .NET 10, Visual Studio 2026 ou Rider. La X32 n'est **pas** nécessaire : simulateur intégré + sortie WASAPI.

## Licence
À définir (INS-12).
