# Contrat : studio vers portail, version 1

HTTPS public, toujours à l'initiative du studio. Préfixe `/api/studio/v1`. En-tête `Authorization: Bearer <jeton d'appareil>`. Erreurs `ProblemDetails` avec `code`. Le fichier [`studio-v1.openapi.json`](studio-v1.openapi.json) fait foi ; ce document l'explique. Les routes sont servies depuis l'étape 11c, celles de l'archive depuis l'étape 08e.

| Route | Appareil | Rythme | Rôle |
|---|---|---|---|
| `POST /pair` | tous | une fois | Échange un code contre un jeton (sans authentification, limité) |
| `GET /hello` | tous | au démarrage, puis toutes les heures | Version, heure du serveur, nom de la station |
| `GET /plan?hours=48` | AntennaLive | 15 s, `ETag` | Écrans, chroniques, sons de secours |
| `GET /media/{id}` | AntennaLive | au besoin | Son, reprise par `Range` |
| `GET /rundowns/{date}` | AntennaLive | 60 s, `ETag` | Conducteurs du jour |
| `GET /inbox` | AntennaLive | 5 s en direct, 30 s sinon, `ETag` | Changements de dernière minute |
| `POST /inbox/{id}/seen` | AntennaLive | | Accusé « Vu » |
| `PUT /state` | AntennaLive | au changement, 15 s au plus | Direct, micro, titre, révision du plan appliquée |
| `PUT /plays/{eventId}` | AntennaLive | à la fin du son | Passage réel |
| `PUT /events/{eventId}` | AntennaLive | au clic | Marqueur |
| `GET /archive` | AntennaLive | à l'ouverture de « Réécouter » | Ce qui est réécoutable dans l'archive |
| `GET /archive/audio` | AntennaLive | à la demande | Son de l'antenne entre deux instants |
| `PUT /encoder/state` | encodeur | 15 s | État de l'encodeur |

## Association
1. Un admin ajoute l'appareil dans le portail (nom, type) et obtient un code `XXXX-XXXX`, à usage unique, valable 10 minutes.
2. L'appareil envoie `POST /pair` avec `{ "code": "…", "version": "…" }` (`version` facultative).
3. Réponse : `{ "token", "deviceId", "name", "kind" }`, `kind` valant `antenna_live` ou `encoder`. Le jeton n'est montré qu'une fois : l'appareil le garde chiffré.
4. `401 unauthenticated` plus tard : appareil révoqué, il faut l'associer à nouveau.

`GET /hello` renvoie `{ "version", "serverTime", "stationName" }`.

### Horloge du studio
Le portail refuse un passage à plus de 5 min dans le futur, mais ne voit pas une horloge en retard : c'est au studio d'avertir, dans les deux sens. Comparer `serverTime` au milieu de l'aller-retour de `/hello`, au démarrage, toutes les heures et après un 422. À partir de 30 s : avertissement. À partir de 5 min : alerte forte. Les heures des passages ne sont jamais corrigées, c'est l'horloge du PC qu'il faut régler.

## `PUT /encoder/state`
Appareil `encoder` seulement (403 sinon), toutes les 15 s, réponse 204. Tous les champs sont obligatoires : `streaming`, `silence`, `clipping`, `lufs` (-100 à 20, `null` si non mesurable), `recording`, `standby` (cet encodeur est le PC de secours), `version` (50 caractères au plus). Seul le dernier état est gardé : après une coupure, rien à renvoyer. Sans état depuis 2 min, l'encodeur est « hors ligne ».

Pendant un direct de la grille publiée, le portail alerte si aucun encodeur associé ne diffuse du son : un secours qui diffuse suffit.

## `GET /plan`
```json
{
  "version": 1,
  "revision": 1842,
  "items": [
    {
      "id": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "kind": "ad_break",
      "label": "Écran 7h20",
      "dueAt": "2027-01-11T06:20:00Z",
      "windowEnd": "2027-01-11T06:35:00Z",
      "mode": "soft",
      "locked": true,
      "air": "studio",
      "intro": null,
      "media": [
        { "id": "0194f3c2-0001-7000-8000-000000000001", "position": 0, "role": "jingle", "title": "Ouverture pub", "artist": null, "durationMs": 4000, "sha256": "…", "expiresAt": null },
        { "id": "0194f3c2-0002-7000-8000-000000000002", "position": 1, "role": "spot", "title": "Boulangerie Martin, version A", "artist": "Boulangerie Martin", "durationMs": 30000, "sha256": "…", "expiresAt": "2027-02-01T00:00:00Z" }
      ]
    }
  ]
}
```
- `kind` comme dans le contrat du plugin, sans `clock`. `intro` : texte de lancement d'une chronique.
- `air` : qui passe l'écran, `studio` ou `h24`. Toujours nul hors `ad_break`. Voir « Écrans publicitaires en direct ».
- `revision` augmente à chaque changement du plan, et à chaque envoi au plugin. L'`ETag` suit toute la réponse : à renvoyer dans `If-None-Match`, 304 si rien n'a changé.
- `hours` : de 1 à 48. Seuls les éléments qui peuvent encore commencer sont donnés, sans ceux déjà passés en H24.
- `media[].id` désigne un fichier précis, toujours le même contenu. Un même son peut être deux fois dans un élément, à deux `position`.
- `media[].expiresAt` : fin de validité du son, `null` ou absent s'il ne périme pas. Passé cet instant, ne plus le lancer.
- Chroniques (`segment`) et secours (`fallback`) : seuls ceux programmés dans les `hours` demandées sont donnés. Un secours remplacé par la chronique attendue garde son `id`, avec un autre son et un autre `kind`.
- `GET /media/{id}` sert les sons du plan et les sons libres des conducteurs proposés par `GET /rundowns`, sinon 404. `ETag` : le `sha256`. Format donné par `Content-Type` : MP3, WAV, FLAC, AAC ou Ogg.
- Un son n'est utilisable qu'après contrôle du `sha256`.
- Un élément absent de la réponse n'est plus à jouer. Une lecture en cours va à son terme.
- `mode` au studio : `strict` est une heure fixe Dure, `soft` une heure fixe Souple, avec les règles d'AntennaLive en Manuel, Assisté et Auto. Dans les deux cas, aucun départ après `windowEnd`, même à la main.
- Une chronique ou un secours ne part jamais seul tant que l'animateur ne l'a pas placé, même en `strict` : signaler l'heure stricte. Non lancé, il sera déclaré manqué.
- Un élément `segment` ou `fallback` porte aujourd'hui un seul son. S'il en a plusieurs un jour, les enchaîner dans l'ordre.
- Un son du plan est joué en entier et à vitesse normale : ni varispeed, ni master tempo, ni enchaînement calé, ni repères de début ou de fin ajoutés, ni fondu qui écourte la fin. Le gain à la lecture est permis.

### Écrans publicitaires en direct
Un écran n'a qu'un détenteur (ADR-46). Champ `air`, ajouté à l'étape 07e.
1. Le studio envoie `live: true`. Le portail retire du H24 les écrans des 4 h à venir, puis les donne avec `air: "studio"`. Le compte avance pendant tout le direct. Relire le plan toutes les 5 s pendant la minute qui suit la prise d'antenne.
2. Un écran resté `h24` pendant le direct était déjà parti dans AzuraCast, ou AzuraCast ne répondait pas. Le studio ne le lance pas.
3. Le studio ne lance que les écrans `studio` du dernier plan reçu, entiers, entre `dueAt` et `windowEnd`. Cette valeur tient pendant une coupure : le portail ne reprend pas un écran confié à un studio muet.
4. `live: false` avec `pendingPlays` à 0 rend au H24 ce qui n'a pas commencé. Le studio ne lance alors plus aucun écran avant un nouveau `live: true` accusé et un plan reçu ensuite. Arrêter ou finir l'écran en cours et envoyer ses passages **avant** cet état.
5. Studio muet : ses écrans attendent son journal, 24 h au plus, avant d'être jugés manqués. Une preuve plus tardive corrige encore.
6. Un écran confié ne change plus à moins d'une minute de son heure, ni tant que le studio est muet : sa preuve retrouve toujours ce qui a été joué.

## `GET /rundowns/{date}`
```json
{
  "version": 1,
  "date": "2027-01-11",
  "rundowns": [
    {
      "id": "0194f3c2-0150-7000-8000-000000000001",
      "blockKey": "0194f3c2-0100-7000-8000-000000000001",
      "show": "Matinale",
      "kind": "live",
      "start": "2027-01-11T06:00:00Z",
      "end": "2027-01-11T08:00:00Z",
      "orphan": false,
      "lines": [
        {
          "id": "0194f3c2-0200-7000-8000-000000000001",
          "type": "sound",
          "label": "Météo",
          "artist": null,
          "durationSeconds": 45,
          "start": "2027-01-11T06:00:00Z",
          "fixedAt": null,
          "toCut": false,
          "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
          "sound": null
        }
      ]
    }
  ]
}
```
- Conducteurs préparés dans le portail, sur la grille publiée. `date` : jour où commence le créneau, heure de la station. D'hier à 13 jours après aujourd'hui, liste vide sinon. Une émission qui passe minuit reste à sa date de début.
- Relire toutes les 60 s avec `If-None-Match`. Les instants sont en UTC, `start` est calculé par le portail.
- `id` du conducteur : stable. `blockKey` peut changer si le créneau est retiré ou remplacé dans la grille.
- `lines[].id` : stable, sauf sur une ligne `ad_break`, dont l'`id` peut changer une fois quand le conducteur est modifié au portail. La suivre par `planItemId`. Son `fixedAt` est toujours `null` : suivre `dueAt` du plan.
- `type` : `sound`, `mic`, `title`, `ad_break`, `note`. `fixedAt` : heure imposée. `toCut` : à sacrifier si l'émission déborde.
- `planItemId` : écran pub ou chronique. Le son, sa validité et le texte de lancement sont ceux de l'élément du plan, et le passage se prouve comme tout son du plan. Élément absent du plan : ligne affichée sans son.
- `sound` : son libre (jingle de la station, son propre à l'émission), avec `id`, `role`, `durationMs`, `sha256`, `expiresAt`. À copier par `GET /media/{id}` et à contrôler comme les autres. Il ne s'envoie pas en passage : il n'est pas au plan.
- `planItemId` et `sound` nuls tous les deux sur une ligne `sound` : son pas encore validé, retiré ou périmé. Rien à jouer.
- Une ligne `title` n'a pas de fichier.
- `orphan` : le créneau n'est plus dans la grille. Le conducteur reste lisible.

## `GET /inbox`
```json
{
  "version": 1,
  "messages": [
    {
      "id": "0194f3c2-0300-7000-8000-000000000001",
      "type": "plan_change",
      "change": "replaced",
      "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
      "label": "Matinale : La chronique éco",
      "dueAt": "2027-01-11T06:20:00Z",
      "windowEnd": "2027-01-11T06:35:00Z",
      "createdAt": "2027-01-11T05:52:10Z",
      "revision": 1843,
      "seenAt": null
    }
  ]
}
```
- Un message naît quand un élément prévu dans moins d'une heure (ou dont l'heure est passée), et dont la fenêtre n'est pas finie, est ajouté, remplacé ou retiré : `change` vaut `added`, `replaced` ou `withdrawn`. Un `change` inconnu : alerte générique « modifié ».
- Un changement d'heure ou une chronique à revalider donne `withdrawn`, puis `added` avec un autre `planItemId` une fois le nouvel élément au plan.
- La réponse est la liste complète : le dernier message de chaque élément, tant que `windowEnd` n'est pas passé. Reconnaître les messages par `id` ; un `id` nouveau est à signaler à l'animateur.
- Le message n'est qu'un avertissement : **le plan reste la seule source** de ce qui se joue.
- `revision` : révision du plan qui porte le changement. Le relire tout de suite si la révision connue est plus basse.
- `POST /inbox/{id}/seen` : sur action de l'animateur seulement. 204, à renvoyer sans risque. 404 `not_found` : ne plus insister.
- Ignorer les `type` inconnus.

### « Appliqué »
Le portail affiche « Studio : appliqué » quand `PUT /state` annonce `planRevision` au moins égale à `revision` **et** `missingMedia` à 0. N'annoncer une révision qu'une fois le plan réellement en place au conducteur et en médiathèque. En répétition, ne pas l'avancer.

`keptItems` (facultatif, 100 au plus) : les `planItemId` dont le studio garde l'ancienne version parce qu'ils ont commencé. À envoyer dès le premier état qui annonce la nouvelle `planRevision`, et tant que c'est vrai. Le portail affiche alors « trop tard », jamais « appliqué ».

## `PUT /events/{eventId}`
```json
{ "type": "marker", "at": "2027-01-11T06:42:10.500Z", "label": "Fou rire" }
```
- `eventId` : UUID créé par AntennaLive. Même corps : 204. Corps différent : 409 `event_conflict`.
- `label` facultatif, coupé au-delà de 200 caractères. `at` est gardé à la milliseconde.
- `type` : `marker` seulement. 400 `invalid_request` sinon.
- Seuls 400 et 409 sont définitifs. Comme un passage, un marqueur attend pendant une coupure ; `at` à plus de 5 min dans le futur : 422 `clock_skew`.
- Un marqueur n'entre pas dans `pendingPlays`.
- Comme un passage, il est reconnu par station et `eventId`, pas par appareil : après une nouvelle association, la file repart sans changement.

## `PUT /plays/{eventId}`
```json
{
  "startedAt": "2027-01-11T06:20:03.120Z",
  "endedAt": "2027-01-11T06:20:33.140Z",
  "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10",
  "mediaId": "0194f3c2-0002-7000-8000-000000000002",
  "mediaPosition": 1,
  "title": null,
  "artist": null,
  "isrc": null,
  "source": "deck_a"
}
```
- Mêmes principes que `plays` d'OnAir-Desk : UUID créé par AntennaLive, renvoi sans risque. Même corps : 204. Corps différent : 409 `event_conflict`.
- Son du plan : `planItemId`, `mediaId` et `mediaPosition` ensemble. Élément remplacé entre-temps : le passage est gardé, sans prouver le nouveau son.
- Titre musical : ces trois champs nuls, `title` et `artist` obligatoires, `artist` pouvant être vide. Au-delà de 300 caractères, le texte est coupé.
- Corps invalide : 400 `invalid_request`. Rien n'est enregistré : le renvoyer tel quel ne sert à rien. Une fois corrigé, il peut repartir avec le même `eventId`.
- `endedAt` = `startedAt` + durée réellement entendue : une pause ne compte pas. Le portail juge sur cette durée. Plus de 2 s de moins que `durationMs` : le son est déclaré partiel.
- Seuls 400 et 409 sont définitifs : le passage est gardé et signalé au studio, mais plus renvoyé. Tout autre échec (401, 422, 429, 5xx, coupure) est réessayé.
- Application arrêtée pendant un son : `endedAt` est la dernière position écrite sur disque, jamais la durée prévue. Aucune position connue : rien n'est envoyé.
- Un passage est reconnu par station et `eventId`, pas par appareil : après une nouvelle association, les passages en attente repartent sans changement. Adresse du portail différente : demander confirmation avant de les envoyer.
- Passages gardés au studio jusqu'à l'accusé, 30 jours au moins. Une répétition hors antenne n'envoie rien.
- `startedAt` à plus de 5 min dans le futur : 422 `clock_skew`, et les admins sont prévenus une fois par jour au plus. À renvoyer plus tard.

## `PUT /state`
```json
{ "live": true, "micOpen": false, "planRevision": 1842, "missingMedia": 0, "pendingPlays": 0, "keptItems": [],
  "nowPlaying": { "title": "Été Indien", "artist": "Joe Dassin", "startedAt": "2027-01-11T06:18:00Z" } }
```
`live` fait foi pendant 45 s. Au-delà, le portail se fie à AzuraCast.

`missingMedia` : sons du plan sans copie valide, ou dont la copie, intègre, est illisible. Les sons libres des conducteurs ne comptent pas.

`pendingPlays` : passages terminés qui seront encore renvoyés, donc sans ceux refusés par 400 ou 409. Au redémarrage, reprendre les passages interrompus avant le premier état. À 0, le journal du studio est complet à cet instant. Un élément prévu pendant un direct n'est déclaré manqué qu'après ce signal, ou 24 h plus tard. En fin de direct : envoyer les passages, puis l'état avec `live: false`.

La révision et les sons manquants servent à dire si un changement de dernière minute est appliqué. L'état du micro est gardé par périodes, d'après l'heure de réception : il donne le temps de parole du rapport d'émission (PIL-05). N'annoncer `micOpen: true` que si un micro est réellement ouvert. Le titre est contrôlé, pas gardé. Un seul AntennaLive actif par station : le dernier état reçu l'emporte.

## `PUT /encoder/state`
```json
{ "streaming": true, "silence": false, "clipping": false, "lufs": -16.2, "recording": true, "standby": false, "version": "2.0.0" }
```

## `GET /archive?from={instant}&to={instant}`
Lecture de l'archive de l'antenne (PIL-04) : le flux public enregistré par le portail, H24 comme direct, pour un passage plus ancien que le tampon du studio. Lecture seule, appareil `antenna_live` (403 sinon), `Cache-Control: private, no-store`.

`from` et `to` vont ensemble ou sont absents tous les deux, `to` après `from`, 1 heure au plus : sinon 400 `invalid_request`, de même pour un `from` à plus de 366 jours d'aujourd'hui. Écrire les instants en UTC, avec `Z`.

```json
{
  "version": 1,
  "oldest": "2026-09-29T00:00:00.000Z",
  "newest": "2026-12-28T14:31:58.000Z",
  "spans": [ { "start": "2026-12-28T14:00:00.000Z", "end": "2026-12-28T14:12:03.200Z" } ],
  "gaps": [ { "start": "2026-12-28T14:12:03.200Z", "end": "2026-12-28T14:12:40.000Z", "cause": "stream" } ]
}
```
- Instants en UTC, à la milliseconde.
- `oldest` et `newest` : étendue de ce qui est lisible maintenant, nuls tous les deux si l'archive est vide. `newest` suit le fichier en cours avec quelques secondes de retard : la base est mise à jour toutes les 5 s, et 1 s est retirée au fichier encore ouvert. Après une reprise du flux, rien de neuf pendant une dizaine de secondes.
- `spans` : périodes lisibles d'un seul tenant, coupées à `from` et `to`, triées. Vide sans `from` et `to`. Demander une de ces périodes à la route du son ne répond jamais `archive_gap`, sauf purge entre-temps.
- `gaps` : trous de la période, coupés à `from` et `to`, avec leur cause : `stream` (flux coupé ou muet), `fallback` (message de repli), `stopped` (portail arrêté), `disk` (écriture impossible), `format` (flux qui n'est pas du MP3). Vide sans `from` et `to`. `end` nul : trou en cours. Un trou n'est annoncé qu'après une dizaine de secondes. Un trou `fallback` garde son son : il est à la fois dans `spans` et dans `gaps`.

## `GET /archive/audio?from={instant}&to={instant}`
MP3 sans réencodage, `from` et `to` obligatoires, 1 heure au plus, `Range` accepté, `Content-Length` donné, coupé à une trame près (26 ms). 400 `invalid_request`, 409 `archive_gap` (trou sans son, ou période pas encore écrite), `Cache-Control: private, no-store`.

Chaque période écoutée est inscrite au journal d'audit du portail (appareil, début, fin). La même période redemandée dans les 10 minutes (déplacement dans le lecteur) n'ajoute pas d'entrée.

## Évolution
Ajouter un champ facultatif : même version. Changer un sens ou retirer un champ : `/v2`, avec `/v1` maintenue pendant une version majeure. Un client ignore les champs qu'il ne connaît pas.
