# Prompt pour la session OnAir-Desk (étape 25d, OAD-12 et OAD-13)

> Appliqué : OnAir-Desk 0.17.0 (PR #39). Le contrat de ce dossier est recopié de cette version.

```text
Ajouter pour le jeton AntennaLive (serveur HTTPS principal, studio par défaut, sans exiger la source
d'automation) :
1. GET /api/connectors/antennalive/regie : version 1, message affiché ou null (id, kind, text, urgent,
   byName, sentAt, remainingMs calculé par le serveur, seen), seenAllowed (réglage regie.kioskSeen),
   cartes de liners actives (id, text).
2. POST /api/connectors/antennalive/regie/seen { "id" } : 204 idempotent, 404 regie_message_not_found,
   403 regie_seen_disabled ; même effet que le « Vu » de l'écran studio, tracé au nom d'AntennaLive.
Tests des deux routes, contrat OpenAPI et docs/a-faire.md à jour.
```
