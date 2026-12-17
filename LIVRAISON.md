# Livraison étape 08b : transport OnAir-Desk, état du studio, micro ON AIR, webhooks

Fonctionnalités : OAD-01 (côté AntennaLive), OAD-02, OAD-03, webhooks génériques (demande PO) avec leur écran de réglage. Décision : ADR-28. Contrat : `docs/api/onair-desk.openapi.yaml`.
Branche conseillée : `feature/etape-08b-onair-desk` (à créer après fusion de 07d et 08a).

Les fichiers sont à copier dans le dépôt en conservant leurs chemins relatifs (26 fichiers : 12 nouveaux dans `src/`, 6 modifiés dans `src/`, 4 nouveaux dans `tests/`, 4 dans `docs/` dont 2 nouveaux dans `docs/api/`). Rien à supprimer.

Remarque de périmètre : l'étape dépasse les trois fonctionnalités de AGENTS.md (OAD-01 à OAD-03 plus webhooks et écran). Choix de l'utilisateur ; découpage possible à la revue (webhooks et écran en 08c).

Vérifications faites : `dotnet build` (0 avertissement), `dotnet test` (107 Integrations, 103 audio, 349 App) et `dotnet format --verify-no-changes` verts. Aucun nouveau paquet NuGet.

**Correctif du 17/12/2026 (branche `fix/oad-contrat-onair-desk`)** : banc de liaison réel contre OnAir-Desk 0.12.0 en Docker. Trois écarts au contrat corrigés ici : `elapsedMs: null` envoyé pour le titre à venir (400), titre non lancé envoyé avec `elapsedMs: null` (400), état jamais renvoyé s'il ne change pas. Le voyant On Air demande OnAir-Desk 0.12.1 (`POST /api/onair` sur le serveur HTTPS principal, branche `fix/antennalive-onair-https`). Contrat recopié depuis OnAir-Desk.

**Dépendance : OnAir-Desk (historique, avant 0.12.0).** Les routes appelées par AntennaLive n'existaient pas encore dans OnAir-Desk. Le prompt prêt à coller est `docs/api/prompt-onair-desk-antennalive.md` (source `antennalive`, type de jeton, `GET /api/connectors/antennalive`, `PUT /api/connectors/antennalive/state`, jeton accepté sur `POST /api/onair`). Elles doivent être servies par le serveur HTTPS principal, pas par l'écoute HTTP réservée à RadioDJ. Tant qu'elles manquent, le voyant OnAir-Desk passe HORS LIGNE sans effet sur l'antenne.

Non vérifié : liaison réelle avec OnAir-Desk (certificat, jeton, temps restant affiché, voyant ON AIR) ; aucun rendu de `WebhookWindow` regardé ; envoi réel d'un webhook vers une cible du studio. À contrôler au studio : bouton Intégrations, Webhooks…, Enregistrer et tester sur une cible réelle ; un micro qui s'ouvre et se ferme déclenche bien un seul événement chacun ; la perte puis le retour de la X32 ne déclenche rien.
Limites connues : en pause, OnAir-Desk continue de compter le temps écoulé (OAD-06, V1) ; un webhook ne rejoue pas les événements manqués ; un nom de machine public est accepté à l'enregistrement mais refusé à la connexion.

ROADMAP : 08b non cochée dans ce livrable, à cocher une fois la liaison réelle validée.

Message de commit proposé : `feat(oad): transport OnAir-Desk, état du studio, micro ON AIR et webhooks (OAD-01 OAD-02 OAD-03)`
