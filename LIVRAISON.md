# Livraison étape 07b : horloge, compteur de parole, bouton panique

Fonctionnalités : ANI-01, ANI-02, ANI-03. Décision : ADR-25.
Branche conseillée : `feature/etape-07b-horloge-panique` (à créer après fusion de 07a).

Les fichiers sont à copier dans le dépôt en conservant leurs chemins relatifs (33 fichiers : 11 nouveaux dans `src/`, 13 modifiés dans `src/`, 5 dans `tests/`, 4 dans `docs/`).

Vérifications faites : `dotnet build` (0 avertissement), `dotnet test` (64 Integrations, 103 audio, 305 App) et `dotnet format --verify-no-changes` verts. Aucun nouveau paquet NuGet.

À vérifier au studio : appui long tactile et souris, lisibilité de l'horloge à 2 m, enchaînement réel des titres de secours (fin de fichier, secours WASAPI), fondu à l'arrêt. La catégorie « Secours » doit exister dans la médiathèque.

Message de commit proposé : `feat(ani): horloge, compteur de parole et bouton panique (ANI-01 ANI-02 ANI-03)`
