# Architecture

## Solution
```
AntennaLive.sln
src/
  AntennaLive.Core         Domaine pur : MediaItem, Cue points, Rundown (conducteur), règles d'enchaînement, heures fixes, IClock. Aucune dépendance.
  AntennaLive.Audio        Moteur : players, mixage, routage, fondus, pré-chargement, ASIO/WASAPI (NAudio). Thread audio dédié.
  AntennaLive.Data         SQLite (WAL) + Dapper, migrations SQL versionnées, repositories.
  AntennaLive.Library      Import, tags (TagLib#), analyse en tâche de fond (durée, silences, loudness R128, BPM), dossiers surveillés.
  AntennaLive.Integrations X32 (OSC), AzuraCast (REST), OnAir-Desk (client), webhooks. Chacun derrière une interface + simulateur.
  AntennaLive.App          WPF / MVVM : fenêtres multi-écrans, ViewModels, DI (Microsoft.Extensions.Hosting).
tests/
  AntennaLive.Core.Tests, AntennaLive.Audio.Tests, AntennaLive.Integrations.Tests
tools/
  X32Simulator (console/WPF) : rejoue faders / ON / user assign
```
Dépendances : `App → (Audio, Library, Integrations, Data) → Core`. Jamais l'inverse.

## Flux d'exécution
```
UI thread (WPF) ──commandes──▶ EngineCommandQueue ──▶ Audio thread (ASIO callback)
     ▲                                                    │
     └──── snapshots d'état (positions, VU, fin dans) ◀───┘  ~30 Hz, lock-free
X32 OSC (UDP) ──événements fader/ON──▶ EngineCommandQueue (sans passer par l'UI)
```
- Le callback audio ne fait que : lire des buffers pré-décodés, mixer, appliquer gains/fondus. Décodage dans un thread de pré-chargement (AUD-03), buffers en anneau.
- Fader start → commande directe au moteur : latence cible < 20 ms.
- Les intégrations publient sur un bus d'événements interne (`IEventBus`) : `TrackStarted`, `TrackEnded`, `MicOn/Off`, `LiveChanged`… OnAir-Desk, AzuraCast, webhooks et as-run log s'y abonnent.
- Chaque intégration : `IHostedService` + reconnexion avec backoff + état `Connected/Degraded/Off` affiché dans la barre d'état.

## Lecteurs (abstraction unique)
`Player` = 1 élément chargé + sortie routée + état (`Empty, Loaded, Playing, Paused, Ending, Played`).
Utilisé par : lecteurs A/B du conducteur, chaque bouton du cart wall (via 4 voies A-D, CW-07), chaque cartouche (CAR-01..03), pré-écoute (PFL).

## Modèle de données (SQLite, principales tables)
| Table | Champs clés |
|---|---|
| `media` | id, path, hash, title, artist, album, year, genre, category_id, duration, cue_in, intro_end, segue, outro_start, fade_out, cue_out, loudness_lufs, bpm, valid_from/to, notes, missing |
| `category` | id, parent_id, name, color |
| `tag`, `media_tag` | étiquettes libres (MED-16) |
| `rundown`, `rundown_item` | conducteur daté ; item : position, type (musique, jingle, micro, chronique, heure fixe, pub…), media_id?, transition (Auto/Stop/Fondu), fixed_time?, fixed_kind (dure/souple), locked, droppable |
| `cart_page`, `cart_button` | page, profil, grille, bouton : media_id, mode (one-shot/loop/toggle), lane, gain, color, group |
| `cartridge_slot` | slot 1-8, sortie, tranche X32, file d'attente |
| `play_log` | as-run : media_id, started_at, ended_at, source (A/B/cart/cartouche) |
| `setting` | clé/valeur JSON (routage, X32, intégrations) |
Marqueurs stockés en **échantillons** ou ms (int64). Migrations : `src/AntennaLive.Data/Migrations/NNN_*.sql`.

Au démarrage, avant ouverture de la fenêtre, `StudioDatabase` active WAL sur `%ProgramData%\AntennaLive\studio.db` et applique les scripts embarqués dans une transaction. La version est conservée dans `PRAGMA user_version`. Ajouter un script numéroté à la suite sans modifier les précédents. La version 001 crée les réglages JSON et les catégories. Les autres tables suivront avec leurs modules.

Les accès SQLite se font hors des threads UI et audio. Pour une sauvegarde à chaud, appeler `BackupAsync` avec un nouveau chemin afin d’inclure les écritures validées du WAL. Protéger les secrets par DPAPI avant tout stockage.

## Journalisation & robustesse
Serilog fichier roulant (`%ProgramData%\AntennaLive\logs`), aucun log dans le callback audio (ring buffer → flush différé). Crash UI ≠ crash audio à terme (V1 : envisager processus audio séparé, cf. DECISIONS).
