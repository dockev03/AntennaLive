# Intégrations

Toutes optionnelles (AZC-01, OAD-05), chacune : interface + implémentation réelle + simulateur + voyant d'état. ⚠️ = à vérifier sur le matériel / la doc officielle avant d'implémenter.

## Behringer X32 — OSC (UDP 10023)
| Besoin | Message OSC |
|---|---|
| Recevoir les changements | envoyer `/xremote` toutes les **< 10 s** (abonnement expire) |
| Statut / découverte | `/info`, `/status` (réponse = connecté) ; broadcast sur le LAN pour découverte |
| Fader tranche NN (01-32) | `/ch/NN/mix/fader` float 0..1 → fader start si franchit le seuil (X32-03) |
| ON tranche | `/ch/NN/mix/on` int 0/1 (X32-07, détection micro X32-04) |
| Touches User Assign | ⚠️ `/-stat/userpar/...` ou mapping MIDI selon config — à capturer avec le simulateur/Wireshark |
| Scène | ⚠️ `/-action/goscene` (X32-09, V2) |
- Micro ouvert = tranche micro `on=1` **et** fader > seuil (configurable, plusieurs tranches).
- Hystérésis sur le seuil pour éviter les rebonds ; debounce ~30 ms.
- Audio : carte X-USB 32×32 via **ASIO** Behringer ; mapping par défaut maquette : cartouches → CH 13-18, cart wall voies A-D → USB 11-18, conducteur → tranche 9.
- Lib : implémentation OSC maison minimale (encode/décode float/int/string) — peu de messages, zéro dépendance.

## AzuraCast (REST)
- Auth : en-tête `X-API-Key` (jeton chiffré DPAPI).
- Now playing H24 + auditeurs + prochain titre : `GET /api/nowplaying/{station}` (AZC-02) ; polling 10-15 s (ou websocket/SSE ⚠️ selon version).
- Médiathèque : `GET /api/station/{id}/files` ; envoi : `POST /api/station/{id}/files` (AZC-03/10) ⚠️.
- Direct : AntennaLive ne diffuse pas lui-même (MVP/V1) — l'encodeur externe (BUTT) se connecte en Streamer/DJ. AntennaLive **vérifie** que le DJ est connecté (`live.is_live` dans now playing, AZC-06) et envoie les métadonnées (Icecast `/admin/metadata` ⚠️, AZC-04).
- Encodeur intégré = AZC-07, **Plus tard**.

## OnAir-Desk
Logiciel maison existant (écran studio/régie). AntennaLive devient une **source d'automation** (`AutomationConnector` côté OnAir-Desk, au même titre que RadioDJ/AzuraCast).
- Réseau interne uniquement, jeton dédié généré par OnAir-Desk, stocké DPAPI (OAD-04).
- AntennaLive → OnAir-Desk (push, à chaque changement) :
  - `Track` en cours + suivant : titre, artiste, durée jusqu'au point de mix, heure de début, intro, outro (OAD-02)
  - `POST /api/onair` micro ouvert/fermé (OAD-03) — **+ webhooks génériques configurables** (demande PO)
  - position de lecture, pause/reprise (OAD-06, V1), live/hors live (OAD-07), heures réelles (OAD-10)
- OnAir-Desk → AntennaLive (V1/V2) : conducteur (OAD-08), recherche médiathèque (OAD-09), messages régie (OAD-12).
- Hors ligne : file des derniers états, **envoi de l'état complet à la reconnexion** (OAD-05), aucune attente côté audio.
- Contrat : schémas partagés versionnés dans `docs/api/onair-desk.openapi.yaml` (à créer, OAD-11). ⚠️ Récupérer le format `Track` et l'interface `AutomationConnector` depuis le code OnAir-Desk avant OAD-01.

## Webhooks génériques (demande PO sur OAD-03)
Config : liste `{événement, URL, méthode, corps template, en-têtes}` déclenchée par le bus d'événements (MicOn/Off, TrackStarted, LiveChanged). Timeout court, fire-and-forget, journalisé.
