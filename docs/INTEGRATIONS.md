# Intégrations

Toutes optionnelles (AZC-01, OAD-05), chacune : interface + implémentation réelle + simulateur + voyant d'état. ⚠️ = à vérifier sur le matériel / la doc officielle avant d'implémenter.

## Behringer X32 : OSC (UDP 10023)
| Besoin | Message OSC |
|---|---|
| Recevoir les changements | envoyer `/xremote` à la connexion puis toutes les **4 s** (l'abonnement expire à 10 s) |
| Statut / découverte | `/info` toutes les 2 s, hors ligne après 6 s sans réponse ; réponse : version serveur, nom serveur, modèle, firmware. Sans adresse fixe : diffusion sur chaque carte réseau ⚠️ à confirmer sur la vraie console |
| Fader tranche NN (01-32) | `/ch/NN/mix/fader` float 0..1 → fader start si franchit le seuil (X32-03) |
| ON tranche | `/ch/NN/mix/on` int 0/1 (X32-07, détection micro X32-04) |
| Liaison stéréo | `/config/chlink/1-2` à `/config/chlink/31-32`, int 0/1 ⚠️ à confirmer sur la vraie console |
| Lire une valeur | la même adresse sans argument. Demandé pour les 32 tranches à chaque connexion |
| Touches User Assign | ⚠️ `/-stat/userpar/...` ou mapping MIDI selon config : à capturer sur la vraie console (Wireshark) |
| Scène | ⚠️ `/-action/goscene` (X32-09, V2) |
- Micro ouvert = tranche micro `on=1` **et** fader > seuil (même seuil que les lecteurs, plusieurs tranches possibles). ⚠️ Effet des mute groups et des DCA sur `on` à vérifier au studio.
- Fader levé au-dessus du seuil, aussitôt. Fader baissé 2 points sous le seuil (ou à la moitié d'un seuil de 1 à 3 %), après 30 ms.
- ⚠️ Un rappel de scène déplace les faders comme un geste et peut lancer des lecteurs : décocher **Fader start actif** avant.
- Audio : carte X-USB 32×32 via **ASIO** Behringer. Paires USB par défaut : conducteur A/B 1/2 et 3/4, cart wall voies A-D 5/6 à 11/12, cartouches 13/14 à 27/28, pré-écoute 31/32. Tranches par défaut (X32-03) : conducteur A 9, cartouches 1 à 6 sur 13 à 18. ⚠️ Câblage des paires stéréo sur les tranches à vérifier au studio : si une cartouche occupe deux tranches liées, la cartouche 2 est en 15.
- Lib : implémentation OSC maison minimale (`OscMessage`, encode/décode float/int/string) : peu de messages, zéro dépendance (ADR-22).
- Simulateur : `dotnet run --project tools/X32Simulator`, puis saisir `127.0.0.1` comme adresse dans la fenêtre **Console X32**. Commandes : `fader 13 0.8`, `on 13 1`, `lier 13 1`, `panne`, `reprise`, `état`, `quitter`. `--reseau` le rend joignable depuis le réseau : hors antenne seulement.

## AzuraCast (REST)
- Dès 08a, le studio fonctionne en mode **Autonome** par défaut. Le réglage d'activation est disponible dans **Outils → Intégrations**. Les échanges REST arrivent en V1 (13a pour la lecture).
- Auth : en-tête `X-API-Key` (clé chiffrée DPAPI `LocalMachine`, liée à l'adresse et à la station). Facultative : le Now Playing des stations publiques est lisible sans clé. AzuraCast accepte aussi `Authorization: Bearer`, non utilisé.
- **Livré en 13a** (ADR-37). Now playing H24 + auditeurs + prochain titre : `GET /api/nowplaying/{station}` (AZC-02), avec le nom court de la station (la doc d'AzuraCast ne documente le numéro que pour `/api/nowplaying_static/`). Schéma relevé le 2026-12-18 dans les entités `backend/src/Entity/Api/NowPlaying` de la branche main d'AzuraCast (dernière version publiée non confirmée) : `station.name`, `listeners.total` (repli sur `current`, annoncé comme amené à disparaître), `live.is_live`, `live.streamer_name`, `live.broadcast_start`, `now_playing.song.title/artist/text`, `now_playing.played_at`, `now_playing.duration`, `playing_next.song`, `is_online`. Lecture tolérante : un champ absent reste inconnu, seul un objet JSON racine est exigé ; réponse plafonnée à 256 Ko, délai de 5 s.
- Polling seul, toutes les 15 s par défaut (réglable de 10 à 60 s), doublé après chaque échec jusqu'à 60 s. Mode dégradé après 3 échecs de suite ou 45 s sans réponse (réglables). 401 ou 403 : voyant CLÉ REFUSÉE ; 404 : STATION INCONNUE ; lecture ralentie à 60 s. Le websocket et le SSE (Centrifugo, `/api/live/nowplaying/websocket` et `/api/live/nowplaying/sse`) ne sont pas utilisés.
- Simulateur : `dotnet run --project tools/AzuraCastSimulator` (HTTPS sur 127.0.0.1:8443 avec le certificat de développement, à approuver une fois par `dotnet dev-certs https --trust`), puis saisir `https://localhost:8443` et la station `radio` dans **Outils → Intégrations**. Options `--port`, `--station`, `--reseau` (hors antenne seulement). Clé exigée si la variable d'environnement `AZURACAST_SIM_KEY` est définie. Commandes : `suivant`, `auditeurs 42`, `direct 1`, `panne délai`, `panne 401`, `panne 500`, `panne json`, `panne 404`, `reprise`, `état`, `quitter`.
- Médiathèque : `GET /api/station/{id}/files` ; envoi : `POST /api/station/{id}/files` (AZC-03/10) ⚠️.
- Direct : AntennaLive ne diffuse pas lui-même (MVP/V1) : l'encodeur externe (BUTT) se connecte en Streamer/DJ. AntennaLive **vérifie** que le DJ est connecté (`live.is_live` dans now playing, AZC-06, livré en 13a : alerte si le direct armé n'est pas vu après le délai réglé, 20 s par défaut) et envoie les métadonnées (AZC-04, livré en 13b, voir plus bas).
- **Livré en 13b** (ADR-38). **Prise et rendu d'antenne** (AZC-05) : bouton **PRENDRE L'ANTENNE / RENDRE L'ANTENNE** du bandeau, qui arme ou désarme le contrôle du direct (`SetLiveExpected`) ; rendu confirmé. **Grille** : `GET /api/station/{station}/schedule?rows=20`, toutes les 60 s, sans clé si l'API publique de la station est activée (sinon la clé est envoyée). Champs lus : `type` (`playlist` ou `streamer`), `name`, `start_timestamp`, `end_timestamp` (repli sur les textes ISO `start` et `end`), `is_now` ; 50 entrées au plus. Heure de reprise du H24 = fin du créneau `streamer` en cours, sinon du prochain qui commence dans les 2 h. Grille muette : dernière heure en grisé, voyant inchangé.
- **Titre du direct** (AZC-04), mode réglable (aucun par défaut), envoyé seulement entre la prise et le rendu, au changement de titre, délai de 5 s, sans nouvel essai :
  - API AzuraCast ⚠️ : `POST /api/station/{station}/nowplaying/update`, formulaire `title` et `artist`, clé dans `X-API-Key` avec le droit *Broadcasting*. Route relevée dans le code (`UpdateMetadataAction`, transmise à Liquidsoap par `custom_metadata`) mais absente de la doc : noms des champs, version d'apparition et effet pendant un DJ connecté à valider sur une vraie instance.
  - Icecast 2.4 ⚠️ : `GET /admin/metadata?mount=/radio.mp3&mode=updinfo&song=Artiste - Titre&charset=UTF-8`, authentification Basic (compte admin ou du point de montage). HTTPS interne seulement (Icecast en TLS ou derrière un proxy HTTPS). Mot de passe chiffré DPAPI `LocalMachine`, lié à l'adresse, au point de montage et à l'utilisateur. Avec AzuraCast, Liquidsoap pousse ses propres métadonnées : le titre peut être écrasé et n'entre pas dans le Now Playing d'AzuraCast. `charset` vient du code d'Icecast, pas de sa doc.
  - Panne : badge du bandeau (TITRE NON ENVOYÉ, TITRE REFUSÉ : ACCÈS, TITRE : ENVOI NON CONFIGURÉ), aucun effet sur l'antenne. Ni clé, ni mot de passe, ni titre dans le journal.
- Simulateur (13b) : `grille 23:00` (créneau de DJ de maintenant à 23:00), `grille aucune`, `métadonnées` (dernier titre reçu et par quel chemin), `panne métadonnées`. Mot de passe Icecast exigé si la variable `ICECAST_SIM_PASSWORD` est définie (utilisateur `admin` ou `source`) ; sinon tout mot de passe non vide est accepté. Routes : `GET /api/station/{id}/schedule`, `POST /api/station/{id}/nowplaying/update`, `GET /admin/metadata` (même port HTTPS).
- Encodeur intégré = AZC-07, **Plus tard**.

## OnAir-Desk
Logiciel maison existant (écran studio/régie). AntennaLive devient une **source d'automation** (`AutomationConnector` côté OnAir-Desk, au même titre que RadioDJ/AzuraCast).
- HTTPS sortant sur le réseau interne. Installer la chaîne de confiance du certificat sur Windows. Le client accepte les adresses IPv4 privées, IPv6 locales uniques et de bouclage, y compris après résolution du nom. Il désactive les redirections et le proxy. Jeton dédié généré par OnAir-Desk, saisi dans **Outils → Intégrations**, stocké avec DPAPI `LocalMachine` (OAD-04). Pour effacer le jeton, désactiver OnAir-Desk puis vider l'adresse et enregistrer.
- AntennaLive → OnAir-Desk (push, à chaque changement) :
  - `Track` en cours + suivant : titre, artiste, durée jusqu'au point de mix, heure de début, intro, outro (OAD-02)
  - `POST /api/onair` micro ouvert/fermé (OAD-03) : **+ webhooks génériques configurables** (demande PO)
  - position de lecture, pause/reprise (OAD-06, V1), live/hors live (OAD-07), heures réelles (OAD-10)
- OnAir-Desk → AntennaLive (V1/V2) : conducteur (OAD-08), recherche médiathèque (OAD-09), messages régie (OAD-12).
- Hors ligne : le service conserve un seul état complet (titre en cours, titre suivant, micro) et le renvoie à la reconnexion, même si cet état est resté identique (OAD-05). Il planifie le prochain essai 2 s après le précédent et annule une tentative qui dépasse 2 s. Les entrées-sorties restent hors du rendu audio. La séquence est validée contre le simulateur en 08a. Le voyant affiche **EN ATTENTE** si OnAir-Desk est activé dans cette version. Depuis 08b, le transport réel (`OnAirDeskHttpTransport`) pousse l'état complet et le micro selon `docs/api/onair-desk.openapi.yaml` (ADR-28), servi par OnAir-Desk depuis 0.12.0 (voyant On Air en HTTPS depuis 0.12.1). Un état inchangé est renvoyé en entier toutes les 15 s (sonde entre deux), pour qu'un redémarrage d'OnAir-Desk ne laisse pas l'écran vide.
- Contrat : `docs/api/onair-desk.openapi.yaml`, **copie du fichier d'OnAir-Desk, qui fait foi** (OAD-11). À recopier à chaque évolution, jamais modifié ici seul : la divergence des deux copies a bloqué la liaison réelle (banc du 17/12/2026). Format `Track` et interface `AutomationConnector` relevés dans le code OnAir-Desk (`packages/shared/src/air.ts`, `apps/server/src/connectors/types.ts`).

## Webhooks génériques (demande PO sur OAD-03)
Config : liste `{événement, URL, méthode, corps template, en-têtes}` déclenchée par le bus d'événements (MicOn/Off, TrackStarted, LiveChanged). Timeout court, fire-and-forget, journalisé.

Réalisé en 08b (ADR-28) : écran **Outils, Intégrations, Webhooks…**, événements MicOn, MicOff et TrackStarted (LiveChanged avec OAD-07), réseau interne seulement, en-têtes chiffrés DPAPI, délai de 3 s, journal sans adresse ni secret. Variables du corps : `{{event}}` (`mic.on`, `mic.off`, `track.started`), `{{title}}`, `{{artist}}`, `{{time}}`.
