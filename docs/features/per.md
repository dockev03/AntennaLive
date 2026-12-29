# PER : Personnalisation

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **PER-01** (Cx 3) **Interface multi-écrans** : Chaque module affecté à un écran (34" coupé en 2 + 24"), plein écran, positions mémorisées.
  - **Livré en 07a** : un module par zone (conducteur et cart wall en moitiés du 34", cartoucheur sur le 24", médiathèque en fenêtre), plein écran sur la zone de travail, position mémorisée et rouverte au démarrage, cart wall et cartoucheur ouverts automatiquement. Voir ADR-24. Le choix module vers écran et le ratio du 34" réglables à l'écran sont livrés en 18c (PER-05).
- **PER-02** (Cx 2) **Interface tactile** : Grandes zones cliquables, aucune action cachée au survol, défilement au doigt.
  - **Livré en 07a** : cibles d'au moins 48 (56 en antenne), aucune action au survol seul, défilement au doigt, glisser après appui maintenu, mode Modes et cases du cart wall.
- **PER-03** (Cx 2) **Charte de la radio** : Nom, logo, couleurs principales définis dans un fichier de configuration / écran admin. Aucun nom de radio codé en dur.
  - **Étape 07c** (avancé de V1) : nom, logo et couleur d'accent de la station lus dans la configuration, affichés dans le bandeau supérieur.
  - **Livré en 07c** : fichier `station.json` du dossier de données (nom 40 caractères au plus, logo PNG de 2 Mo au plus dans ce même dossier, accent `#RRGGBB` assez clair pour le fond sombre). Fichier absent : nom du logiciel et accent par défaut. Champ invalide : ignoré, journalisé par nom de champ, les autres restent pris en compte. Pas encore d'écran d'administration : le fichier se pose à la main. Voir ADR-26.
- **PER-04** (Cx 2) **Thèmes et lisibilité** : Thème sombre (par défaut, comme la vidéo) / clair, taille de police réglable.
  - **Étape 07c** (avancé de V1) : un dictionnaire de thème unique (couleurs, polices, tailles) utilisé par toutes les fenêtres, thème sombre broadcast, taille de police réglable. Le thème clair reste en V1.
  - **Livré en 07c** : `Theme.xaml` (couleurs, polices, tailles), thème sombre seul, utilisé par la fenêtre principale, le bandeau, les vues des lecteurs et les styles de contrôles ; un test interdit toute couleur en dur dans ces fichiers.
  - **Livré en 18c** (ADR-55) : thème clair (`Theme.Light.xaml`) et taille de police de 90 à 130 %, réglés dans **Apparence** (Réglages, Affichage), pris en compte au démarrage suivant (`appearance.v1`). Un accent de charte trop clair est ignoré sur le thème clair.
  - **Livré en 07d** : cart wall, cartoucheur, médiathèque, fenêtre X32 et dialogues raccordés au dictionnaire. Le pied du cart wall indique la sortie USB de la voie A (voies supplémentaires en CW-07). Le contrôle des couleurs XAML couvre toutes les fenêtres. **Reporté** : taille de police réglable et thème clair (livrés en 18c).

## V1

- **PER-05** (Cx 3) **Disposition des écrans configurable** : Choisir quel module va sur quel écran, ratio de découpage du 34".
  - **Livré en 18c** (ADR-55) : écran **Disposition des écrans** (Réglages, Affichage) : écran de chaque module, ouverture au démarrage, part du conducteur de 30 à 70 % sur l'écran partagé. **Appliquer** replace les fenêtres, **Appliquer et mémoriser** enregistre `layout.v1`.
- **PER-06** (Cx 3) **Assistant de premier lancement** : Nom et logo de la radio, carte son, X32, dossiers médias, AzuraCast, OnAir-Desk.
- **PER-13** (Cx 1) **Icône de l'application** : Icône propre à AntennaLive (ondes vertes sur fond bleu nuit, modèle : [icone-source.png](../assets/icone-source.png)), redessinée en plusieurs tailles (16 à 256 px) pour l'exécutable, les fenêtres et la barre des tâches. Sans zone de notification.
  - **Livré en 32a** : six barres vertes (`#52E1BE`) sur fond `#070B11`, neuf tailles calées au pixel, générées par `tools/generate-icon.ps1`. Portée par l'exécutable de l'application et du superviseur ; les fenêtres et la barre des tâches la reprennent de l'exécutable.
- **PER-14** (Cx 2) **Contrôles modernes** : Ascenseurs fins, listes déroulantes, champs de saisie, menus et infobulles dessinés dans le thème, pour les apparences sombre, claire et contraste élevé. Cibles tactiles et défilement au doigt conservés (PER-02). Aucun paquet NuGet.
  - **Livré en 32b** : `Controls.xaml` dessine les ascenseurs (trait de 6, zone de prise de 14, curseur d'au moins 48), les champs de saisie, mot de passe et date (calendrier compris), les listes déroulantes, les menus contextuels et les infobulles, avec les pinceaux du thème. Les curseurs de réglage, boutons radio, tableaux, listes simples, onglets, barres de progression et la barre de titre Windows gardent leur aspect d'origine.
- **PER-15** (Cx 3) **Réglages réunis** : Un seul bouton **Réglages** ouvre une fenêtre à rubriques (son, routage, sécurité antenne, liaisons, affichage, accès, maintenance). La colonne de droite de la fenêtre principale disparaît. Droits inchangés (mode Admin, vue simplifiée).
  - **Livré en 32c** (ADR-96) : bouton **Réglages** dans la rangée du haut, sept rubriques. Une saisie abandonnée est oubliée à la fermeture. Un réglage enregistré illisible ajoute **⚠** au bouton, qui ouvre alors la bonne rubrique ; un routage invalide s'affiche aussi dans la fenêtre principale. L'enregistrement du routage demande désormais le code Admin, comme le prévoyait l'ADR-56. La fenêtre principale garde un panneau replié **Lecteur manuel**. Les fondus se règlent par défaut seulement, plus fichier par fichier. Les fenêtres existantes (Intégrations, Console X32, Télécommande, etc.) s'ouvrent depuis leur rubrique, contenu inchangé.
- **PER-16** (Cx 3) **Conducteur allégé** : Mode Manuel / Assisté / Auto en trois boutons côte à côte, menu **Ajouter** pour les lignes spéciales, actions regroupées pour la ligne sélectionnée. Panique, ON AIR et alertes toujours visibles, aucune action cachée au survol.
  - **Livré en 32d** : mode en trois boutons sous le bandeau à l'antenne ; **+ Ajouter** ouvre Stop, Micro, Note et Commentaire ; les actions de la ligne sélectionnée sont dans un cadre qui porte son nom (actions impossibles grisées). **Annuler**, **Rétablir**, **Ajuster à l'heure fixe**, **Arrêter la PFL** et **Commentaires** restent hors du cadre. L'état audio, le voyant **LIM** et le bandeau d'erreur ne défilent plus. Répétition, impression et export PDF restent des boutons.
- **PER-17** (Cx 2) **Écrans harmonisés** : Cart wall, cartoucheur et médiathèque alignés sur les contrôles et la présentation de PER-14 à PER-16.
- **PER-07** (Cx 2) **Raccourcis clavier configurables** : Chaque action importante a un raccourci modifiable. *Livré en 17d (ADR-52) : écran Réglages → Affichage → Raccourcis clavier, une touche par action, conflits et touches réservées refusés, panique en appui long.*

- **PER-08** (Cx 3) **Profils animateurs et droits** : Comptes Admin / Animateur : l'animateur ne peut pas modifier la configuration ni supprimer des médias.
  - **Livré en 21a** (ADR-56) : choix du profil et code à 6 chiffres à l'ouverture (un profil sans code s'ouvre d'un tap), mode administrateur par code à 6 chiffres (retombée après 10 minutes sans action), codes réglés dans Réglages, Accès, Codes d'accès, temporisation après des codes faux, oubli du code Admin réglé par le fichier `reset-admin.flag`. L'animateur ne modifie ni la configuration ni les profils du cart wall ; aucun droit n'est demandé pour l'antenne. La suppression de médias n'existe pas encore dans l'application : `DeleteMedia` attend cette fonction.
- **PER-09** (Cx 2) **Interface bilingue FR / EN** : Textes de l'interface traduisibles (utile pour diffusion à d'autres radios).
  - **Livré en 21b** (ADR-57) : choix **Français / English** dans **Apparence**, pris en compte au démarrage suivant (`language.v1`). Chaque `XxxText.resx` a son `XxxText.en.resx` (environ 1 000 textes) ; un test vérifie les mêmes clés et les mêmes paramètres `{0}` des deux côtés. Les journaux techniques et le message du superviseur restent en français.
- **PER-10** (Cx 3) **Mode simplifié** : Masque les fonctions avancées pour les animateurs débutants.
  - **Livré en 21b** (ADR-57) : case **Mode simplifié** dans **Apparence** (réglage du poste, `simplified.v1`, pris en compte au démarrage suivant). Masque les réglages sauf Apparence (32c), le lecteur manuel, le journal de diffusion, l'éditeur de disposition, les repères Verrouiller / À couper / Heure fixe du conducteur, l'import OnAir-Desk, et dans la médiathèque les marqueurs, métadonnées, étiquettes, validité, vérification et réassociation des fichiers, catégories, dossiers surveillés, AzuraCast et loudness. L'antenne reste complète.
- **PER-11** (Cx 1) **Thème haut contraste** : Couleurs adaptées aux daltoniens et aux studios très lumineux.
  - **Livré en 21b** (ADR-57) : troisième thème dans **Apparence** (`Theme.HighContrast.xaml`, mêmes clés que le thème sombre). Fond noir, texte blanc, accent jaune ; un test calcule un contraste d'au moins 7 pour 1 entre chaque texte et son fond.

## Hors périmètre et décisions ouvertes

- **PER-12** (Cx 4) **[Plus tard]** **Multi-studios** : Plusieurs postes ou studios partageant la même médiathèque.
