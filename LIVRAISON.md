# Livraison 10a : mixage interne et vumètres (AUD-10, AUD-08)

Branche conseillée : `feature/etape-10a-mixage-interne` (à créer depuis `main`).

46 fichiers (8 nouveaux, 38 modifiés), à copier en conservant leurs chemins relatifs. Rien à supprimer. Ne pas copier ce fichier. Aucun paquet NuGet, aucune migration de base.

## Ce qui change
- Sans X-USB, conducteur A et B, cart wall et cartouches sont additionnés sur la sortie Windows par défaut. Ce mode remplace l'ancien secours limité au conducteur A.
- Deux boutons : « Activer X-USB (secours : mixage interne) » et « Mixage interne (sans console) ». MODE DÉGRADÉ n'apparaît que si X-USB était demandée et manque.
- Vumètres sur A, B, la voie du cart wall, chaque cartouche et le programme ; voyant SAT en cas de dépassement.
- Le fader start agit sur tous les lecteurs affectés, aussi en mixage interne.
- La pré-écoute reste réservée à X-USB (10b).

Nouveaux fichiers : `LevelMeter.cs`, `LevelMeterView.cs`, `MeterBallistics.cs`, `MainWindow.Meters.cs`, et quatre fichiers de tests (`InternalMixTests`, `InternalMixFaderTests`, `InternalMixWindowChecks`, `MeterBallisticsTests`).

## Vérifications faites
- `dotnet build` : 0 avertissement. `dotnet test` : 582 réussis (109 + 113 + 360). `dotnet format --verify-no-changes` : vert.
- `StudioPlayersTests` (32 voies X-USB) passe sans modification.
- Essai sur la carte son réelle du poste, à niveau inaudible : somme exacte de quatre lecteurs, en choix direct et en repli faute de pilote X-USB.
- Rendu des trois fenêtres contrôlé sur capture.

## À vérifier
- À l'oreille : enchaînement A vers B, cart wall et cartouches par-dessus, SAT.
- Avec la console : repli quand X-USB est débranchée, vumètres pendant la sortie 32 voies.

Message de commit proposé : `feat(aud): mixage interne sans console et vumètres (AUD-10 AUD-08)`
