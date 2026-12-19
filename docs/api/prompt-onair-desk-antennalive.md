# Prompt pour la session OnAir-Desk (étape 08b, OAD-01)

> Appliqué : OnAir-Desk 0.12.0, puis 0.12.1 pour le voyant On Air. Le contrat dans ce dossier inclut la v2 livrée avec OnAir-Desk 0.13.0 (PR #34). Ce prompt historique décrit la v1.

À coller dans une session ouverte sur le dépôt OnAir-Desk. Contrat : `onair-desk.openapi.yaml` (même dossier).

```text
Contexte : AntennaLive (logiciel d'antenne radio) devient une source d'automation d'OnAir-Desk,
comme RadioDJ et AzuraCast. AntennaLive POUSSE son état ; il ne se fait pas interroger.
Travaille sur une branche dédiée, petits commits, aucun nouveau paquet sans accord, aucun secret
dans les journaux.

À faire (apps/server, packages/shared) :
1. Ajouter la source `antennalive` à AUTOMATION_SOURCES (packages/shared/src/air.ts) et au réglage
   `automationSource`, avec son entrée dans l'interface d'administration.
2. Ajouter le type de jeton `antennalive` (apps/server/src/db/connector-tokens.ts) : génération,
   affichage une seule fois, comparaison par hachage, comme `radiodj` et `onair`.
3. Un `AntennaLiveConnector` (interface AutomationConnector) qui garde le dernier état reçu et
   l'envoie au cœur par `ctx.update({ nowPlaying, next })`. Il calcule
   `startedAt = ctx.now() - elapsedMs` pour le titre en cours ; `startedAt` reste null pour le suivant.
   Pas d'appel à `ctx.fail` tant qu'AntennaLive est silencieux : l'état reste celui du dernier envoi.
4. Routes, servies par le serveur HTTPS PRINCIPAL (pas par l'écoute HTTP réservée à RadioDJ),
   authentifiées par `Authorization: Bearer <jeton antennalive>`, limitées en débit et en taille (4 Kio) :
   - GET /api/connectors/antennalive : 200 {"ok":true,"version":1} ou 401.
   - PUT /api/connectors/antennalive/state : corps selon le schéma `State` de
     docs/api/onair-desk.openapi.yaml (zod dans packages/shared, version 1 seulement, champs
     inconnus refusés). 204 si pris en compte, 400 si invalide, 401 sans jeton valide.
     Idempotent. Un état identique renvoyé après coupure doit rafraîchir l'affichage.
   - POST /api/onair existant : accepter AUSSI le jeton `antennalive`. Un `on` répété ne doit pas
     remettre `since` à zéro. Corps `{"state":"on"|"off"}`.
5. Ne jamais journaliser le jeton reçu (comme pour RadioDJ).

Critères d'acceptation (tests dans apps/server/test) :
- PUT valide : `nowPlaying.startedAt` = heure serveur moins `elapsedMs` ; `durationMs`, `introMs`,
  `outroMs` repris tels quels ; suivant sans `startedAt`.
- PUT sans jeton, avec un jeton `radiodj` ou `onair` : 401. Corps invalide ou version 2 : 400.
- Même PUT envoyé deux fois à 30 s d'écart avec `elapsedMs` croissant : le temps restant reste juste.
- POST /api/onair avec jeton `antennalive` : voyant et chronomètre micro mis à jour ; `on` répété
  ne change pas `since`.
- Jeton `antennalive` jamais présent dans les journaux.
- Bascule de source : passer de `radiodj` à `antennalive` coupe proprement l'ancien connecteur.
Mets à jour la documentation du dépôt (jeton, source, routes) et dis-moi quand c'est prêt : je
validerai ensuite la liaison réelle depuis AntennaLive (adresse HTTPS interne, certificat, jeton).
```
