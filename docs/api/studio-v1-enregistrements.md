# Proposition : émissions enregistrées au studio (studio vers portail)

**Statut : proposé le 28/12/2026, rien n'est servi.** Copie de la proposition du portail (`docs/api/proposition-studio-enregistrements.md`), qui fait foi. Elle sera intégrée à [studio-v1.md](studio-v1.md) à son étape 18c.

Fonctionnalités : PAD-01 à PAD-03 ici, ENR-04 et ENR-05 côté AntennaLive.

## Principe
1. Le studio enregistre une émission hors antenne, en une ou plusieurs parties (fichiers audio), avec la liste des titres de chaque partie.
2. Il la rattache au conducteur d'un créneau « enregistré », lu par `GET /rundowns/{date}` (`kind: "recorded"`, existant). Seuls les créneaux qui ont une émission ont un conducteur, d'hier à 13 jours.
3. Le portail reçoit, contrôle, place les écrans pub entre les parties et diffuse en H24.

Appareil `antenna_live` seulement (403 sinon). Mêmes règles d'authentification et d'erreurs que le reste du contrat.

## Routes

| Route | Rôle |
|---|---|
| `PUT /recordings/{recordingId}` | Déclare ou redéclare l'émission et ses parties |
| `POST /recordings/{recordingId}/parts/{partId}/upload` | Ouvre ou reprend l'envoi d'une partie |
| `PUT /recordings/{recordingId}/parts/{partId}/upload?offset={n}` | Envoie un morceau |
| `POST /recordings/{recordingId}/parts/{partId}/upload/complete` | Termine une partie |
| `GET /recordings/{recordingId}` | État côté portail |
| `DELETE /recordings/{recordingId}` | Abandonne tant que ce n'est pas figé |

`recordingId` et `partId` : UUID créés par AntennaLive.

## `PUT /recordings/{recordingId}`
```json
{
  "rundownId": "0194f3c2-0150-7000-8000-000000000001",
  "title": "Les années 80, émission du 15 janvier",
  "replaces": null,
  "parts": [
    {
      "partId": "0194f3c2-0400-7000-8000-000000000001",
      "position": 0,
      "fileName": "partie-1.mp3",
      "size": 28800000,
      "sha256": "…",
      "durationMs": 1200000,
      "adBreakAfter": true,
      "tracks": [
        { "offsetMs": 32000, "durationMs": 214000, "title": "Été Indien", "artist": "Joe Dassin", "isrc": null }
      ]
    }
  ]
}
```
- `parts` : 1 à 20, `position` à partir de 0 sans trou. Chaque partie suit les limites d'un dépôt : 500 Mo, 3 h, formats de CHR-01.
- `adBreakAfter` : le studio a prévu une coupure pub après cette partie. Le portail y place les écrans du créneau, dans l'ordre. Le studio n'envoie jamais de son publicitaire.
- `tracks` : titres entendus dans la partie, `offsetMs` depuis son début. Liste vide permise.
- Même corps : 204. Corps différent : accepté tant que rien n'est figé, et les parties dont le `sha256` n'a pas changé restent acquises.
- Un créneau a une seule émission. Une autre existe déjà : 409 `slot_taken`, avec `recordingId` ; la remplacer en la nommant dans `replaces`.
- Créneau inconnu ou qui n'est pas « enregistré » : 404 `not_found`. Émission figée : 409 `recording_frozen`.

## Envoi d'une partie
Même mécanisme que le dépôt du portail (ADR-30) : `POST` renvoie `{ "id", "size", "received", "chunkSize" }` ; morceaux dans le corps, empreinte dans `X-Chunk-SHA256` ; `complete` vérifie le `sha256` déclaré. Erreurs du dépôt inchangées (taille, place disque, décalage, morceau abîmé). Un envoi sans morceau depuis 24 h est abandonné.

## `GET /recordings/{recordingId}`
```json
{
  "status": "ready",
  "problems": [],
  "frozenAt": "2027-01-15T18:00:00Z",
  "parts": [ { "partId": "0194f3c2-0400-7000-8000-000000000001", "status": "ready", "received": 28800000 } ],
  "screens": [ { "planItemId": "0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10", "afterPosition": 0 } ]
}
```
- `status` : `uploading`, `analyzing`, `rejected`, `ready`, `aired`, `partial`, `missed`.
- `problems` : codes stables à traduire, par exemple `not_audio`, `silent`, `too_long_for_slot`, `screen_unplaced`. Seuls les deux premiers donnent `rejected`.
- `frozenAt` : passé cet instant, plus aucun changement. Proposé : 1 h avant le début du créneau.

## Ce que le studio garde
La file d'envoi survit à un redémarrage et à une coupure. Les fichiers sont conservés jusqu'à `aired` ou `partial`, puis selon le réglage du studio.

## À vérifier avant 18c
- Droits : un jeton d'appareil pourra écrire des fichiers, ce qu'il ne fait pas aujourd'hui. Fichiers traités comme hostiles, mêmes contrôles qu'un dépôt ; mettre `SECURITY.md` à jour.
- Le dépôt actuel rattache un envoi à une personne : prévoir un propriétaire « appareil » (migration).
- QO-15 à QO-17 du portail.
