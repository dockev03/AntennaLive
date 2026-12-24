# POR : Liaison AzuraPortail

Contrat : [studio-v1.md](../api/studio-v1.md). Colonnes : ID · Cx (complexité 1-5) · Fonctionnalité.

## V1

- **POR-01** (Cx 3) **Association et horloge** : Outils → Intégrations → Portail (adresse https, code, état, dernière synchronisation, dissociation), jeton chiffré DPAPI, voyant, alerte si l'horloge du PC est décalée.
- **POR-02** (Cx 2) **Plan de diffusion** : lu toutes les 15 s avec `ETag`, gardé sur disque, il sert pendant une coupure et après un redémarrage.
- **POR-03** (Cx 3) **Copies des sons** : téléchargement avec reprise, jouable seulement après contrôle `sha256`, purge quand le plan ne l'utilise plus.
- **POR-04** (Cx 4) **Écrans publicitaires au conducteur** : proposés à leur heure, groupés et verrouillés. Son manquant : sons valides joués, écran non proposé s'il ne reste aucun spot.
- **POR-05** (Cx 4) **Passages réels** : écrans et titres de la catégorie Musiques partis pendant une prise d'antenne, sans perte ni doublon.
- **POR-06** (Cx 2) **État du studio** : direct, passages en attente, révision du plan, sons manquants.

**Livré en 29a** (ADR-84) : POR-01 à POR-03. **Livré en 29b** (ADR-85) : POR-04, puis vitesse bloquée, volume mesuré et fin de fenêtre. **Livré en 29c** (ADR-86) : POR-05 et POR-06. La mise en service demande d'abord la recette contre le vrai portail (`INTEGRATIONS.md`).
