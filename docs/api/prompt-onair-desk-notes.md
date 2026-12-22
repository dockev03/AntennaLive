# Prompt pour la session OnAir-Desk (étape 25e, OAD-14)

> Appliqué : OnAir-Desk 0.18.0 (PR #40). Le contrat de ce dossier est recopié de cette version.

```text
AntennaLive publie son catalogue par PUT /api/connectors/antennalive/catalog (version 1).
AntennaLive est la seule source des étiquettes et des notes de titre ; OnAir-Desk les affiche
en lecture seule.
1. GET /api/connectors/antennalive : ajouter "catalogVersion": 2, sans changer "version" (3).
2. PUT .../catalog : accepter la version 1 (inchangée) et la version 2, où chaque titre porte
   "note" (1 à 4000 caractères ou null). Un lot version 1 efface les notes stockées.
3. Afficher la note en lecture seule dans le sélecteur de titres (texte brut). Ne pas la
   recopier dans les conducteurs, l'afficher sur l'écran studio ni la journaliser.
Tests des routes, contrat OpenAPI et docs à jour.
```
