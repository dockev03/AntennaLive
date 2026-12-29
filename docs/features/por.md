# POR : Liaison AzuraPortail

Contrat : [studio-v1.md](../api/studio-v1.md). Colonnes : ID · Cx (complexité 1-5) · Fonctionnalité.

## V1

- **POR-01** (Cx 3) **Association et horloge** : Réglages → Liaisons → Intégrations → Portail (adresse https, code, état, dernière synchronisation, dissociation), jeton chiffré DPAPI, voyant, alerte si l'horloge du PC est décalée.
- **POR-02** (Cx 2) **Plan de diffusion** : lu toutes les 15 s avec `ETag`, gardé sur disque, il sert pendant une coupure et après un redémarrage.
- **POR-03** (Cx 3) **Copies des sons** : téléchargement avec reprise, jouable seulement après contrôle `sha256`, purge quand le plan ne l'utilise plus.
- **POR-04** (Cx 4) **Écrans publicitaires au conducteur** : proposés à leur heure, groupés et verrouillés. Entiers ou pas du tout (POR-17).
- **POR-05** (Cx 4) **Passages réels** : écrans et titres de la catégorie Musiques partis pendant une prise d'antenne, sans perte ni doublon.
- **POR-06** (Cx 2) **État du studio** : direct, passages en attente, révision du plan, sons manquants.

**Livré en 29a** (ADR-84) : POR-01 à POR-03. **Livré en 29b** (ADR-85) : POR-04, puis vitesse bloquée, volume mesuré et fin de fenêtre. **Livré en 29c** (ADR-86) : POR-05 et POR-06. La mise en service demande d'abord la recette contre le vrai portail (`INTEGRATIONS.md`).
- **POR-07** (Cx 3) **Chroniques du plan** : éléments `segment` et `fallback`, sons copiés et contrôlés comme les écrans, validité `expiresAt`, comptés dans les sons manquants.
- **POR-08** (Cx 4) **Chroniques en médiathèque** : catégorie Chroniques avec heure prévue, lancement, validité et secours. Retirées ou périmées : grisées et non lançables, sans couper une lecture.
- **POR-09** (Cx 2) **Lancement d'une chronique** : par l'animateur seulement, jamais après la fin de fenêtre, heure stricte signalée, origine gardée depuis la médiathèque, le conducteur ou le cart wall, passage envoyé comme pour un écran.
- **POR-10** (Cx 3) **Conducteurs du portail** : hier et aujourd'hui, lus toutes les 60 s avec `ETag`, gardés sur disque, sons libres copiés.
- **POR-11** (Cx 4) **Charger le conducteur du portail** : au choix de l'émission, dans un nouveau conducteur, sans chargement automatique.
- **POR-12** (Cx 4) **Rechargement** : changement signalé (conducteur suivi par son `id`, écran par `planItemId`), lignes jouées et ajouts du studio gardés, confirmation avant d'écraser, annulable.

**Livré en 29d et 29e** (ADR-87, ADR-88) : POR-07 à POR-12. La recette contre le vrai portail reste à faire.

- **POR-13** (Cx 3) **Alertes de dernière minute** : messages du portail au bandeau (libellé, heure prévue, ajouté, remplacé ou retiré), bouton **Vu** gardé pendant une coupure, plan relu sans attendre. Jamais d'effet direct sur le conducteur.
- **POR-14** (Cx 3) **Révision appliquée** : `planRevision` et `missingMedia` annoncés pour le plan réellement en place au conducteur et en médiathèque.
- **POR-15** (Cx 2) **Marqueurs** : bouton et raccourci antenne prise, instant figé au clic, libellé facultatif, envoi sans perte ni doublon.

**Livré en 29f** (ADR-89, ADR-90) : POR-13 à POR-15.

**Complété en 29g** après les réponses du portail : `keptItems` dans l'état pour les écrans commencés que le plan change ou retire (POR-14) ; un `change` inconnu donne l'alerte « modifié » (POR-13).

- **POR-16** (Cx 4) **Un seul détenteur** : seuls les écrans confiés au studio (`air`) partent, antenne prise et confirmée par le portail. Ce droit tient pendant une coupure et un redémarrage ; rendre l'antenne le retire aussitôt. Autres écrans grisés, avec la raison.
- **POR-17** (Cx 4) **Écran entier et à son heure** : départ entre `dueAt` et `windowEnd`, même à la main, tous les sons valides ou rien. Jamais repris une fois commencé. Un écran souple se déplace d'un bloc dans sa fenêtre.
- **POR-18** (Cx 3) **Preuves avant l'antenne rendue** : écran fini ou arrêté, passages envoyés, puis seulement la fin du direct.

**Livré en 29h** (ADR-91) : POR-16 à POR-18.
