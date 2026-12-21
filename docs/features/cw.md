# CW : Cart wall

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **CW-01** (Cx 2) **Grille de boutons configurable** : Grille N × M (ex : 4 × 6) de boutons de sons instantanés, taille adaptée au tactile.
- **CW-02** (Cx 2) **Pages / onglets** : Plusieurs pages (Jingles, Beds, Effets, page par émission ou par animateur).
- **CW-03** (Cx 2) **Affichage d'état par bouton** : Titre, temps restant, couleur de catégorie, bouton rouge quand il joue, barre de progression.
- **CW-04** (Cx 2) **Modes de bouton** : One-shot, boucle (beds), toggle (appui = stop), redémarrage depuis le début.
- **CW-05** (Cx 1) **Fondu à l'arrêt** : Arrêt avec fondu court réglable au lieu d'une coupe sèche.
- **CW-06** (Cx 1) **Affectation par glisser-déposer** : Glisser un son de la médiathèque sur une case pour l'affecter.

## V1

- **CW-07** (Cx 3) **Voies multiples (A à D)** : Plusieurs voies de lecture indépendantes, chacune routée sur sa sortie / tranche (comme Voie A-D dans la vidéo). *Livré en 17a (ADR-49) : voie fixée par case, A par défaut, pied à quatre voies avec un Stop chacune.*
- **CW-08** (Cx 3) **Raccourcis clavier / Stream Deck** : Déclenchement par touches clavier, pavé programmable ou Elgato Stream Deck. *Livré en 17d (ADR-52) : le Stream Deck est un clavier, la touche agit quand une fenêtre d'antenne a le focus ; actions : cases du cart wall, arrêts, cartouches.*
- **CW-09** (Cx 2) **Sauvegarde des pages par animateur** : Chaque animateur retrouve ses jingles et ses pages à l'ouverture de son profil. *Livré en 17b (ADR-50) : profil minimal sans compte ni droit, le profil ouvert est mémorisé.*
- **CW-10** (Cx 1) **Verrouillage des pages** : Empêche de déplacer ou vider une case par erreur pendant le direct. *Livré en 17b (ADR-50) : cadenas manuel, non mémorisé ; les sons se lancent normalement.*
- **CW-11** (Cx 1) **Gain et couleur par bouton** : Volume et couleur réglables case par case. *Livré en 17b (ADR-50) : gain de -24 à +6 dB appliqué après la normalisation, huit couleurs.*
- **CW-12** (Cx 2) **Groupes exclusifs** : Un seul élément d'un groupe à la fois (ex : lancer un bed arrête l'autre bed). *Livré en 17a (ADR-49) : groupes 1 à 8 par case, arrêt avec le fondu d'arrêt sur les autres voies, toutes pages confondues.*

- **CW-13** (Cx 3) **Atténuation automatique** : Un jingle lancé baisse temporairement le bed ou le titre en cours. *Livré en 23b (ADR-69) : option « Atténue les autres » par case ; les lecteurs A/B et les cartouches baissent de 12 dB (réglable de -24 à -3) tant qu'elle joue.*
- **CW-14** (Cx 2) **Import / export de pages** : Partager une page de jingles entre animateurs ou entre radios. *Livré en 23c (ADR-70) : fichier `.alpage` par page, import en nouvelle page après rapprochement des titres (chemin, ISRC, artiste + titre), réservé à l'Admin.*
