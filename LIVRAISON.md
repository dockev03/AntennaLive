# Livraison docs : clôture de 08b et découpage de la V1

Branche conseillée : `docs/decoupage-v1` (à créer depuis `main`, après fusion de 08b et de `fix/oad-contrat-onair-desk`).

Documentation seule, aucun code. 6 fichiers modifiés, à copier en conservant leurs chemins relatifs. Rien à supprimer. Ne pas copier ce fichier.

- `docs/ROADMAP.md` : 08b cochée, 09 différée jusqu'à la réception de la X32, V1 découpée en 31 étapes et une recette (10a à 20d), modifications d'OnAir-Desk par étape, points à trancher.
- `docs/features/oad.md` : livraisons 08a et 08b, précisions sur OAD-06, OAD-08 et OAD-10 d'après les sources d'OnAir-Desk 0.12.1.
- `docs/features/README.md` : PER-03 et PER-04 comptées dans le MVP.
- `docs/DECISIONS.md` : statut de l'ADR-28 (appliquée des deux côtés). Aucune nouvelle décision.
- `docs/api/prompt-onair-desk-antennalive.md` : marqué comme appliqué.
- `README.md` : état du projet et prérequis (il annonçait encore l'étape 00a).

Vérifications faites : chaque fonctionnalité V1 restante figure dans une seule étape, 3 au plus par étape. Build et tests non relancés (aucun code touché).

Message de commit proposé : `docs: clôture de 08b et découpage de la V1 en étapes`
