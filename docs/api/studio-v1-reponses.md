# Portail : précisions au contrat studio-v1

Réponses du portail reçues le 24/12/2026, absentes de [studio-v1.md](studio-v1.md) à la copie (commit `3ccd1dc`). À reporter dans le contrat côté AzuraPortail.

## Passages en attente

- `pendingPlays` = passages qui seront encore renvoyés.
- Seuls `400` et `409` sont définitifs : ils ne comptent plus. `401`, `422`, `429`, `5xx` et coupures restent comptés et sont réessayés.
- `409 event_conflict` : la première version reçue compte.
- `400 invalid_request` : rien n'est enregistré. C'est un bug : garder le passage 30 jours et le signaler. Une fois corrigé, il peut repartir avec le même `eventId`.

## Arrêt brutal pendant un son

- Au départ du son, écrire `eventId`, `startedAt` et le son ; puis la position toutes les 5 s au plus, hors du thread audio.
- Au redémarrage, clore avec `endedAt` = dernière position écrite, jamais la durée prévue. Aucune position écrite : ne rien envoyer.
- Faire cette reprise avant le premier `PUT /state`.

## Nouvelle association après un `401`

Les passages en attente sont acceptés (reconnus par station et `eventId`) : garder les mêmes `eventId` et les mêmes corps. Si l'adresse du portail a changé, demander confirmation avant de les envoyer.

## Horloge

Le contrat ne fixe que le refus `422` à plus de 5 min d'avance. AntennaLive avertit dans les deux sens : à 30 s, avertissement ; à 5 min, alerte forte. `serverTime` est comparé au milieu de l'aller-retour. `/hello` au démarrage, toutes les heures et après un `422`. Les heures des passages ne sont jamais corrigées.

## À confirmer

- `endedAt` = `startedAt` + durée réellement entendue (une pause ne gonfle pas le passage) ?
- `mode: strict` au studio : le contrat ne le décrit que pour le H24.
