# Livraison étape 07c : thème unique, charte, bandeau complet, conducteur

Fonctionnalités : PER-04, PER-03. Décision : ADR-26. L'habillage du cart wall et du cartoucheur passe en 07d (ligne ajoutée à la ROADMAP).
Branche conseillée : `feature/etape-07c-theme-bandeau` (à créer après fusion de 07b).

Les fichiers sont à copier dans le dépôt en conservant leurs chemins relatifs (26 fichiers : 6 nouveaux dans `src/`, 14 modifiés dans `src/`, 2 dans `tests/`, 4 dans `docs/`).
**À supprimer du dépôt** : `src/AntennaLive.App/Theme.Banner.xaml` (remplacé par `Theme.xaml`).

Vérifications faites : `dotnet build` (0 avertissement), `dotnet test` (64 Integrations, 103 audio, 334 App dont 29 nouveaux) et `dotnet format --verify-no-changes` verts. Aucun nouveau paquet NuGet.

Non vérifié : aucun rendu à l'écran n'a été regardé (les tests chargent le XAML de la fenêtre principale, pas son aspect). À contrôler au studio : lisibilité du bandeau, du restant (48) et des lignes colorées à 2 m ; le bandeau sur fenêtre étroite (780) ; un `station.json` réel avec logo PNG et accent (à poser dans `C:\ProgramData\AntennaLive\`, par exemple `{ "name": "Ma Radio", "logo": "logo.png", "accent": "#FF8800" }`).

Message de commit proposé : `feat(per): thème unique, charte de la station, bandeau complet et conducteur (PER-04 PER-03)`
