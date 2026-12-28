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
| Scène | ⚠️ `/-action/goscene` (X32-09, V1 étape 24a) |
- Micro ouvert = tranche micro `on=1` **et** fader > seuil (même seuil que les lecteurs, plusieurs tranches possibles). ⚠️ Effet des mute groups et des DCA sur `on` à vérifier au studio.
- Fader levé au-dessus du seuil, aussitôt. Fader baissé 2 points sous le seuil (ou à la moitié d'un seuil de 1 à 3 %), après 30 ms.
- ⚠️ Un rappel de scène déplace les faders comme un geste et peut lancer des lecteurs : décocher **Fader start actif** avant.
- Audio : carte X-USB 32×32 via **ASIO** Behringer. Paires USB par défaut : conducteur A/B 1/2 et 3/4, cart wall voies A-D 5/6 à 11/12, cartouches 13/14 à 27/28, pré-écoute 31/32. Tranches par défaut (X32-03) : conducteur A 9, cartouches 1 à 6 sur 13 à 18. ⚠️ Câblage des paires stéréo sur les tranches à vérifier au studio : si une cartouche occupe deux tranches liées, la cartouche 2 est en 15.
- Lib : implémentation OSC maison minimale (`OscMessage`, encode/décode float/int/string) : peu de messages, zéro dépendance (ADR-22).
- Simulateur : `dotnet run --project tools/X32Simulator`, puis saisir `127.0.0.1` comme adresse dans la fenêtre **Console X32**. Commandes : `fader 13 0.8`, `on 13 1`, `lier 13 1`, `panne`, `reprise`, `état`, `quitter`. `--reseau` le rend joignable depuis le réseau : hors antenne seulement.

## AzuraCast (REST)
- Dès 08a, le studio fonctionne en mode **Autonome** par défaut. Le réglage d'activation est disponible dans **Réglages → Liaisons → Intégrations**. Les échanges REST arrivent en V1 (13a pour la lecture).
- Auth : en-tête `X-API-Key` (clé chiffrée DPAPI `LocalMachine`, liée à l'adresse et à la station). Facultative : le Now Playing des stations publiques est lisible sans clé. AzuraCast accepte aussi `Authorization: Bearer`, non utilisé.
- **Livré en 13a** (ADR-37). Now playing H24 + auditeurs + prochain titre : `GET /api/nowplaying/{station}` (AZC-02), avec le nom court de la station (la doc d'AzuraCast ne documente le numéro que pour `/api/nowplaying_static/`). Schéma relevé le 2026-12-18 dans les entités `backend/src/Entity/Api/NowPlaying` de la branche main d'AzuraCast (dernière version publiée non confirmée) : `station.name`, `listeners.total` (repli sur `current`, annoncé comme amené à disparaître), `live.is_live`, `live.streamer_name`, `live.broadcast_start`, `now_playing.song.title/artist/text`, `now_playing.played_at`, `now_playing.duration`, `playing_next.song`, `is_online`. Lecture tolérante : un champ absent reste inconnu, seul un objet JSON racine est exigé ; réponse plafonnée à 256 Ko, délai de 5 s.
- Polling seul, toutes les 15 s par défaut (réglable de 10 à 60 s), doublé après chaque échec jusqu'à 60 s. Mode dégradé après 3 échecs de suite ou 45 s sans réponse (réglables). 401 ou 403 : voyant CLÉ REFUSÉE ; 404 : STATION INCONNUE ; lecture ralentie à 60 s. Le websocket et le SSE (Centrifugo, `/api/live/nowplaying/websocket` et `/api/live/nowplaying/sse`) ne sont pas utilisés.
- Simulateur : `dotnet run --project tools/AzuraCastSimulator` (HTTPS sur 127.0.0.1:8443 avec le certificat de développement, à approuver une fois par `dotnet dev-certs https --trust`), puis saisir `https://localhost:8443` et la station `radio` dans **Réglages → Liaisons → Intégrations**. Options `--port`, `--station`, `--reseau` (hors antenne seulement). Clé exigée si la variable d'environnement `AZURACAST_SIM_KEY` est définie. Commandes : `suivant`, `auditeurs 42`, `direct 1`, `panne délai`, `panne 401`, `panne 500`, `panne json`, `panne 404`, `reprise`, `état`, `quitter`. Flux public du retour H24 (16d) : `http://127.0.0.1:8000/listen/radio/radio.mp3`, une boucle MP3 (option `--flux-fichier`) ou un la à 440 Hz encodé au lancement, port réglable par `--flux-port`. Commandes `flux`, `flux retard 8`, `flux coupe`, `flux ok`.
- **Livré en 13c** (ADR-39). **Médiathèque** (AZC-03) : `GET /api/station/{station}/files?per_page=500&page=N`, clé avec le droit *Media* d'AzuraCast (`X-API-Key`), délai de 15 s par page, réponse plafonnée à 8 Mo, 500 pages au plus. Relevé le 2026-12-18 dans `FilesController`, les entités `Api/StationMedia` et `StationMediaMetadata` de la branche main. ⚠️ Forme de la réponse à confirmer sur une vraie instance : la doc annonce un tableau, le code passe par la pagination ; le client lit les deux (tableau, ou objet `rows` et `total_pages`). Champs lus : `id`, `unique_id`, `path`, `title` (repli sur `text`, puis le nom du fichier), `artist`, `album`, `genre`, `length` (s), et dans `extra_metadata` : `cue_in`, `cue_out`, `cross_start_next` (s depuis le début), `fade_out` (s **depuis la fin**), lus aussi sous l'ancien préfixe `liq_` ⚠️ ; nombre, texte décimal ou « m:ss ». `fade_in` et `amplify` sont ignorés (pas d'équivalent ; le volume reste réglé par AntennaLive, ADR-35). Un titre sans `id` ou sans chemin est ignoré.
- **Téléchargement** : `GET /api/station/{station}/file/{id}/play` (`PlayAction`, fichier entier, même droit *Media*), délai de 10 min, 2 Go au plus, copié par morceaux dans `<fichier>.part` renommé à la fin. ⚠️ En-têtes et reprise (Range) non vérifiés.
- **Règles** (ADR-39) : copie locale dans `azuracast_media` ; un titre est reconnu par `unique_id`, un titre absent d'une lecture complète est marqué retiré, jamais effacé. Dédoublonnage : lien déjà fait, sinon même chemin local (dossier choisi + chemin AzuraCast). Tags d'AzuraCast reportés sur les titres rattachés (un champ vide garde la valeur locale), cues seulement dans les marqueurs vides (la saisie locale l'emporte), et pas du tout si les durées diffèrent de plus de 1 s. Jamais en direct : rien ne part entre PRENDRE et RENDRE L'ANTENNE ni pendant un titre des lecteurs A/B ; une opération en cours s'arrête. Planning : jours et heures locales, un créneau manqué en direct part après. Panne : message dans la vue, dernière copie gardée, aucun effet sur l'antenne.
- Simulateur (13c) : routes `GET /api/station/{id}/files` (tableau sans `per_page`, objet paginé avec) et `GET /api/station/{id}/file/{id}/play` (WAV muet de la durée du titre). Six titres par défaut, cues sur un titre sur deux. Clé exigée (non vide ; égale à `AZURACAST_SIM_KEY` si elle est définie). Commandes `médias 500`, `médias retirer 2`, `panne médias`.

- **Livré en 25b** (ADR-78). **Envoi d'un média** (AZC-10), clé avec le droit *Manage Station Media* : `GET /files` avant (un chemin existant serait écrasé), puis `POST /api/station/{station}/files/upload` au protocole Flow.js (multipart, morceaux de 2 Mo, 90 s par morceau, champs `currentDirectory`, `flowChunkNumber`, `flowTotalChunks`, `flowChunkSize`, `flowCurrentChunkSize`, `flowTotalSize`, `flowIdentifier`, `flowFilename`, `flowRelativePath`, `file`), relecture de la liste, puis `PUT /api/station/{station}/file/{id}` (`title`, `artist`, `album`, `genre`). `POST /files` (base64) n'est pas utilisé : la configuration Docker par défaut limite la requête à 50 Mo. Un fichier illisible répond 200 avec `success` à faux et reste stocké. AzuraCast renomme les fichiers reçus : le nom envoyé est déjà réduit à `a-z 0-9 _ -`. Relevé le 2026-12-21 sur la branche main (`FlowUploadAction`, `Service/Flow`, `FilesController`). ⚠️ À valider sur une vraie instance.
- Simulateur (25b) : routes `POST /api/station/{id}/files/upload` et `PUT /api/station/{id}/file/{id}`, commandes `panne envoi`, `stockage plein`, `fichier illisible`.
- Direct : AntennaLive ne diffuse pas lui-même (MVP/V1) : l'encodeur externe (BUTT) se connecte en Streamer/DJ. AntennaLive **vérifie** que le DJ est connecté (`live.is_live` dans now playing, AZC-06, livré en 13a : alerte si le direct armé n'est pas vu après le délai réglé, 20 s par défaut) et envoie les métadonnées (AZC-04, livré en 13b, voir plus bas).
- **Livré en 13b** (ADR-38). **Prise et rendu d'antenne** (AZC-05) : bouton **PRENDRE L'ANTENNE / RENDRE L'ANTENNE** du bandeau, qui arme ou désarme le contrôle du direct (`SetLiveExpected`) ; rendu confirmé. **Grille** : `GET /api/station/{station}/schedule?rows=20`, toutes les 60 s, sans clé si l'API publique de la station est activée (sinon la clé est envoyée). Champs lus : `type` (`playlist` ou `streamer`), `name`, `start_timestamp`, `end_timestamp` (repli sur les textes ISO `start` et `end`), `is_now` ; 50 entrées au plus. Heure de reprise du H24 = fin du créneau `streamer` en cours, sinon du prochain qui commence dans les 2 h. Grille muette : dernière heure en grisé, voyant inchangé.
- **Titre du direct** (AZC-04), mode réglable (aucun par défaut), envoyé seulement entre la prise et le rendu, au changement de titre, délai de 5 s, sans nouvel essai :
  - API AzuraCast ⚠️ : `POST /api/station/{station}/nowplaying/update`, formulaire `title` et `artist`, clé dans `X-API-Key` avec le droit *Broadcasting*. Route relevée dans le code (`UpdateMetadataAction`, transmise à Liquidsoap par `custom_metadata`) mais absente de la doc : noms des champs, version d'apparition et effet pendant un DJ connecté à valider sur une vraie instance.
  - Icecast 2.4 ⚠️ : `GET /admin/metadata?mount=/radio.mp3&mode=updinfo&song=Artiste - Titre&charset=UTF-8`, authentification Basic (compte admin ou du point de montage). HTTPS interne seulement (Icecast en TLS ou derrière un proxy HTTPS). Mot de passe chiffré DPAPI `LocalMachine`, lié à l'adresse, au point de montage et à l'utilisateur. Avec AzuraCast, Liquidsoap pousse ses propres métadonnées : le titre peut être écrasé et n'entre pas dans le Now Playing d'AzuraCast. `charset` vient du code d'Icecast, pas de sa doc.
  - Panne : badge du bandeau (TITRE NON ENVOYÉ, TITRE REFUSÉ : ACCÈS, TITRE : ENVOI NON CONFIGURÉ), aucun effet sur l'antenne. Ni clé, ni mot de passe, ni titre dans le journal.
- Simulateur (13b) : `grille 23:00` (créneau de DJ de maintenant à 23:00), `grille aucune`, `métadonnées` (dernier titre reçu et par quel chemin), `panne métadonnées`. Mot de passe Icecast exigé si la variable `ICECAST_SIM_PASSWORD` est définie (utilisateur `admin` ou `source`) ; sinon tout mot de passe non vide est accepté. Routes : `GET /api/station/{id}/schedule`, `POST /api/station/{id}/nowplaying/update`, `GET /admin/metadata` (même port HTTPS).
- **Livré en 25a** (ADR-77). **Historique du direct** (AZC-08) : seul le mode « API AzuraCast » l'alimente, le titre revenant de Liquidsoap vers AzuraCast ; reprise contrôlée dans le Now Playing (TITRE NON REPRIS après 2 lectures et 30 s), un seul nouvel essai 5 s après un échec, pas de rattrapage après coup. Si l'encodeur (BUTT) envoie aussi ses titres, couper cet envoi : risque de doublons ou d'écrasement (déduit du code, non essayé). ⚠️ À valider sur une vraie instance. **Grille** (AZC-11) : même lecture `schedule?rows=20` toutes les 60 s ; pied du 24" et fenêtre **Grille H24…** ; en panne, dernière grille grisée avec son heure.
- Simulateur (25a) : un titre reçu par l'API passe dans le Now Playing et l'historique (`historique`), `panne historique` (accepté, jamais repris), `grille journée` (quatre playlists programmées).
- **Livré en 16d** (ADR-48). **Retour antenne H24** (AZC-12) : lecture du flux public saisi dans AntennaLive (http ou https, MP3 ou AAC selon les codecs Media Foundation de Windows), sans clé ni API. Le voyant de réception suit le son décodé, pas le Now Playing. Délais : 1 s de réserve, alerte de perte après 3 s sans son, échec de connexion après 15 s sans son, nouvel essai toutes les 5 s. ⚠️ Comportement sur une vraie instance AzuraCast (Icecast ou HLS) à vérifier ; HLS n'est pas pris en charge.
- Encodeur intégré = AZC-07, **Plus tard**.

## OnAir-Desk
Logiciel maison existant (écran studio/régie). AntennaLive devient une **source d'automation** (`AutomationConnector` côté OnAir-Desk, au même titre que RadioDJ/AzuraCast).
- HTTPS sortant sur le réseau interne. Installer la chaîne de confiance du certificat sur Windows. Le client accepte les adresses IPv4 privées, IPv6 locales uniques et de bouclage, y compris après résolution du nom. Il désactive les redirections et le proxy. Jeton dédié généré par OnAir-Desk, saisi dans **Réglages → Liaisons → Intégrations**, stocké avec DPAPI `LocalMachine` (OAD-04). Pour effacer le jeton, désactiver OnAir-Desk puis vider l'adresse et enregistrer.
- AntennaLive → OnAir-Desk (push, à chaque changement) :
  - `Track` en cours + suivant : titre, artiste, durée jusqu'au point de mix, heure de début, intro, outro (OAD-02)
  - `POST /api/onair` micro ouvert/fermé (OAD-03) : **+ webhooks génériques configurables** (demande PO)
  - position de lecture, pause/reprise (OAD-06, V1), live/hors live (OAD-07), heures réelles (OAD-10)
  - catalogue de la médiathèque (OAD-09)
- OnAir-Desk → AntennaLive (V1) : conducteur (OAD-08), messages régie et liners (OAD-12, OAD-13). Les étiquettes et notes partagées (OAD-14) et le simulateur AntennaLive (OAD-15) font aussi partie de la V1.
- **Livré en 25d** (ADR-80). OnAir-Desk 0.17.0 sert `GET /api/connectors/antennalive/regie` (message affiché, autorisation du « Vu », cartes de liners actives) et `POST …/regie/seen`. AntennaLive lit la régie toutes les 3 s, avec un délai de 2 s. Les messages et les liners s'affichent dans la colonne régie du cartoucheur.
- Hors ligne : le service conserve un seul état complet (titre en cours, titre suivant, micro) et le renvoie à la reconnexion, même si cet état est resté identique (OAD-05). Il planifie le prochain essai 2 s après le précédent et annule une tentative qui dépasse 2 s. Les entrées-sorties restent hors du rendu audio. La séquence est validée contre le simulateur en 08a. Le voyant affiche **EN ATTENTE** si OnAir-Desk est activé dans cette version. Depuis 08b, le transport réel (`OnAirDeskHttpTransport`) pousse l'état complet et le micro selon `docs/api/onair-desk.openapi.yaml` (ADR-28), servi par OnAir-Desk depuis 0.12.0 (voyant On Air en HTTPS depuis 0.12.1). Un état inchangé est renvoyé en entier toutes les 15 s (sonde entre deux), pour qu'un redémarrage d'OnAir-Desk ne laisse pas l'écran vide.
- Depuis 16a, la sonde annonce la version maximale acceptée. AntennaLive la lit avant chaque envoi d'état et choisit le schéma v1 ou v2. La position vient de l'instantané du conducteur, avec projection sur l'horloge monotone pendant la lecture. Une discontinuité de 100 ms ou plus est republiée au prochain cycle de 2 s. Les petits écarts sont recalés au renvoi périodique. Une pause fige la position en v2. Les clients et serveurs v1 restent compatibles.
- Le signal `live` v2 suit **Prendre l'antenne** et **Rendre l'antenne**, même si l'intégration AzuraCast locale est désactivée. OnAir-Desk 0.13.0 lui donne la priorité tant que le dernier état v2 accepté a moins de 45 s, puis reprend l'indication AzuraCast. Le voyant micro garde sa route dédiée.
- **Livré en 16b** (ADR-46). OnAir-Desk 0.14.0 sert `GET /api/connectors/antennalive/rundown` sur HTTPS avec le jeton existant. L'import associe les médias par titre et artiste normalisés si la correspondance est unique et le fichier présent. Chaque ligne garde le couple d'identifiants OnAir-Desk et l'adresse d'origine. Le PUT d'état négocie jusqu'à v3 et transmet éventuellement cette référence dans `nowPlaying` à l'adresse d'origine.
- Le journal as-run inscrit les passages à envoyer dans la même transaction que l'heure de départ. Le worker de pointage envoie un passage toutes les 3 s au plus, indépendamment de l'état et du micro. `PUT /api/connectors/antennalive/plays/{eventId}` reçoit le même UUID et la même heure UTC à chaque réessai. Un refus définitif est conservé en base et signalé dans le conducteur. Un ancien serveur ou une panne laisse les événements en attente. L'écran studio doit avoir commencé le déroulé pour que le pointage affecte le bilan. Les essais utilisent le simulateur OnAir-Desk.
- **Livré en 16c** (ADR-47). Dans **Réglages → Liaisons → Intégrations**, activer **Publier le catalogue de ce poste** sur un seul poste par instance OnAir-Desk. L'option est désactivée par défaut. OnAir-Desk 0.15.0 reçoit le lot complet avec `PUT /api/connectors/antennalive/catalog` sur HTTPS et le jeton AntennaLive. Le worker publie au démarrage si activé, vérifie les changements toutes les minutes et renvoie le lot après cinq minutes sans publication. L'envoi a un délai maximal de 30 s. La copie SQLite reste consultable en cas de panne. OnAir-Desk signale une copie de plus de 15 minutes.
- Le lot contient des identifiants locaux opaques, titres, artistes, années, durées jusqu'au point de mix exploitable, intros depuis le cue-in et étiquettes. Chemins et fichiers audio restent en local. Les notes de titre aussi, sauf si **Partager les notes de titre** est coché (OAD-14, ADR-81, OnAir-Desk 0.18.0). Au-delà des limites (50 000 titres, 16 Mio et bornes par champ), la publication échoue en entier. La fenêtre Intégrations indique l'état du catalogue. Le worker du catalogue est indépendant du rendu audio et des envois d'état, de micro et de pointage.
- Contrat : `docs/api/onair-desk.openapi.yaml`, **copie du fichier d'OnAir-Desk, qui fait foi** (OAD-11). À recopier à chaque évolution, jamais modifié ici seul : la divergence des deux copies a bloqué la liaison réelle (banc du 17/12/2026). Format `Track` et interface `AutomationConnector` relevés dans le code OnAir-Desk (`packages/shared/src/air.ts`, `apps/server/src/connectors/types.ts`).

### Simulateur AntennaLive (OAD-15, ADR-79)

Faux direct pour les essais de bout en bout, à n'utiliser que sur un **OnAir-Desk de test** :

```bash
export ONAIRDESK_SIM_TOKEN=<jeton AntennaLive de l'instance de test>
dotnet run --project tools/AntennaLiveSimulator -- --url https://onair-desk.lan
dotnet run --project tools/AntennaLiveSimulator -- --url https://onair-desk.lan --scenario conducteur --pas 5
```

Commandes au clavier : `direct on|off`, `suivant`, `pause`, `reprise`, `avance 30`, `micro on|off`, `arret`, `silence 60`, `conducteur`, `catalogue` (remplace le catalogue publié), `état`, `quitter`. Le prompt pour les tests côté OnAir-Desk est dans `docs/api/prompt-onair-desk-e2e.md`.

## Webhooks génériques (demande PO sur OAD-03)
Config : liste `{événement, URL, méthode, corps template, en-têtes}` déclenchée par le bus d'événements (MicOn/Off, TrackStarted, LiveChanged). Timeout court, fire-and-forget, journalisé.

Réalisé en 08b (ADR-28) : écran **Réglages, Liaisons, Intégrations, Webhooks…**, événements MicOn, MicOff, TrackStarted et LiveChanged (OAD-07), réseau interne seulement, en-têtes chiffrés DPAPI, délai de 3 s, journal sans adresse ni secret. Pendant une répétition (CON-26, ADR-66), aucun événement ne part. Variables du corps : `{{event}}` (`mic.on`, `mic.off`, `track.started`), `{{title}}`, `{{artist}}`, `{{time}}` et `{{live}}` (`true` à la prise, `false` au rendu).

## Télécommande web (ANI-10, ADR-76)

Serveur HTTPS d'AntennaLive, port 8443 par défaut, réservé au réseau local. Contrat interne à la page fournie, sans garantie de stabilité pour un autre client.

| Requête | Effet |
|---|---|
| `GET /`, `/app.js`, `/app.css`, `/texts.json` | Page et textes, sans authentification |
| `POST /api/pair` `{code}` | 204 et cookie ; 401 code faux ou expiré ; 429 trop d'essais |
| `GET /api/state` | Studio et page de la tablette ; 401 sans accès |
| `POST /api/press`, `/api/stop` `{row, column, mediaId}` | `{result}` : `done`, `changed`, `late`, `panic`, `refused` ; 429 au-delà de 5 par seconde |

Les `POST` exigent l'en-tête `Origin` du serveur et du JSON.

**Recette au studio.** Activer dans **Réglages → Liaisons → Télécommande**, accepter la demande Windows, vérifier que le réseau du poste est « Privé ». Sur la tablette, ouvrir l'adresse affichée, comparer l'empreinte, accepter, saisir le code. Lancer et arrêter une case cart wall ouvert puis fermé, couper le Wi-Fi (bandeau jaune, commandes bloquées), couper l'accès au studio (retour à l'écran de code), déclencher une panique (commande refusée).

## Supervision (INS-14, ADR-83)

Point de santé HTTPS d'AntennaLive, port 8444 par défaut, désactivé par défaut. Activation, port, jeton et pare-feu dans **Réglages → Maintenance → Supervision** (mode Admin). Toute requête exige l'en-tête `Authorization: Bearer <jeton>` ; adresses privées seulement ; lecture seule (`GET`, `HEAD`).

| Route | Réponse |
|---|---|
| `GET /health` | `{status, components: {audio, x32, azuraCast}}` ; 503 seulement si l'audio est `down` ou `stale` |
| `GET /health/audio`, `/health/x32`, `/health/azuracast` | `{status, state}` ; 503 si `down` ou `stale` |

`status` : `ok`, `degraded`, `down`, `disabled`, `stale`. `state` :

- audio : `xusb`, `mix`, `fallback` (secours, `degraded`), `offline` ;
- X32 : `connected`, `searching`, `offline`, `disabled` ;
- AzuraCast : `online`, `connecting`, `degraded`, `unauthorized`, `stationNotFound`, `notConfigured`, `invalidSettings`, `disabled` (tout état autre que `online` et `disabled` répond 503) ;
- `stale` : le studio n'a rien publié depuis plus de 10 s (interface figée ou en cours de fermeture ; le son peut encore sortir).

401 sans jeton valide, 404 route inconnue, 405 autre méthode. Aucun titre, chemin ni secret dans les réponses.

**Uptime Kuma.** Une sonde « HTTP(s) » par composant : adresse affichée au studio, en-tête `{"Authorization": "Bearer <jeton>"}`, codes acceptés 200-299, option « Ignorer les erreurs TLS » (certificat auto-signé). Appli arrêtée : connexion refusée, sonde en échec. Grafana lit le même JSON avec une source de données JSON.

**Recette au studio.** Activer, accepter la demande Windows, vérifier que le réseau du poste est « Privé », noter le jeton, créer les sondes depuis le serveur de supervision, puis débrancher la X32, couper AzuraCast et déconnecter l'audio.

## AzuraPortail (POR, ADR-84 à ADR-91)

Portail hébergé à distance. AntennaLive est le client : HTTPS sortant, aucun port ouvert au studio. Contrat : [api/studio-v1.md](api/studio-v1.md) (copie du portail reçue le 24/12/2026, avec chroniques, conducteurs, messages et marqueurs). Réglage dans **Réglages → Liaisons → Intégrations → Portail** ; voyant PORTAIL au bandeau. Portail injoignable : dernier plan et copies gardés, aucun effet sur l'antenne.

Passages réels : écrans et catégorie Musiques, antenne prise seulement. Ils attendent en base pendant une coupure ; la fenêtre Portail montre ceux en attente et ceux refusés. **Renommer la catégorie Musiques arrête l'envoi des titres.** Après un plantage de moins de 10 min, l'antenne est reprise seule ; au-delà, la reprendre.

Chroniques (ADR-87) : visibles en médiathèque, catégorie Chroniques, lancées à la main. Conducteurs (ADR-88) : **Charger le conducteur du portail** au-dessus du conducteur, rechargement proposé quand le portail change.

Dernière minute (ADR-89) : bandeau avec bouton **Vu**, lu toutes les 5 s antenne prise, 30 s sinon. Marqueurs (ADR-90) : bouton **Marqueur** ou F9, antenne prise seulement, libellé facultatif ; ils attendent en base pendant une coupure.

Écrans et H24 (ADR-91) : **prendre l'antenne avec Internet**, sinon aucun écran n'est confié au studio et le bandeau le dit. Ensuite une coupure ne change rien : les écrans confiés partent à leur heure et leurs passages attendent. **Rendre l'antenne à la fin du direct** : pendant un écran, AntennaLive propose de le finir d'abord.

Archive de l'antenne (ANI-14, ADR-95) : routes `GET /archive` et `GET /archive/audio`, appelées seulement depuis la fenêtre **Réécouter**. Portail sans ces routes : message « mettez-le à jour ». **Recette restante, sur le vrai portail** : réécouter un passage H24 de la veille par **Aller à**, envoyer un extrait en cartouche, comparer le décalage avec le tampon local, couper Internet puis revenir au tampon local, vérifier l'entrée au journal d'audit.

Tests : faux portail `tests/AntennaLive.App.Tests/FakePortal.cs`.

**Recette.** Créer un appareil AntennaLive dans le portail, associer, vérifier le nom de la station et le nombre de sons copiés ; couper Internet et redémarrer ; révoquer l'appareil puis réassocier ; décaler l'horloge de Windows de 1 min puis de 6 min. Planifier un écran souple puis un strict : ils entrent au conducteur 1 h avant et, antenne prise, se jouent en entier à leur heure. Antenne non prise ou écran resté au H24 : grisé, rien ne le lance. Prendre l'antenne, couper Internet 2 h, relancer l'application : les écrans du studio partent toujours, une seule fois. Antenne prise, diffuser un écran et un titre avec une pause : durées exactes dans le portail. Couper Internet pendant un écran puis le rétablir ; tuer `AntennaLive.App` pendant un spot puis relancer ; rendre l'antenne pendant un spot : aucun doublon, aucun écran déclaré manqué à tort. Planifier une chronique : elle apparaît avec son lancement et sa validité ; la retirer pendant sa lecture : elle finit puis se grise ; la lancer depuis la médiathèque antenne prise : un seul passage. Charger un conducteur, couper Internet 2 h, puis le modifier au portail et recharger : rien de joué n'est perdu, pas d'écran en double. Antenne prise, remplacer au portail une chronique prévue dans 20 min : bandeau en moins de 10 s, « Studio : appliqué » seulement après la copie du nouveau son. Cliquer Vu Internet coupé, puis rétablir : le portail le reçoit. Poser un marqueur hors ligne, fermer et relancer : il arrive une seule fois, à l'heure du clic. Vérifier qu'aucune alerte ni aucun marqueur ne touche une lecture en cours.
