# MED : Médiathèque

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **MED-01** (Cx 2) **Import de fichiers audio** : Glisser-déposer de fichiers ou de dossiers entiers (MP3, WAV, FLAC, AAC, OGG) dans la base.
- **MED-02** (Cx 1) **Lecture automatique des tags** : Récupération titre, artiste, album, année, genre, durée depuis les tags ID3 / Vorbis à l'import.
- **MED-03** (Cx 2) **Catégories et sous-catégories** : Musiques, Jingles, Beds, Pubs, Habillage, Flashs, Chroniques, Effets… avec couleur par catégorie reprise partout dans l'interface.
- **MED-04** (Cx 2) **Recherche instantanée multicritère** : Recherche au fil de la frappe sur titre / artiste / catégorie / année, résultats glissables vers le conducteur, le cart wall ou le cartoucheur.
- **MED-05** (Cx 3) **Marqueurs de lecture** : Cue in, fin d'intro (début du chant), point d'enchaînement (segue), début d'outro, fade out, cue out. Indispensable pour un rendu pro.
- **MED-06** (Cx 2) **Pré-écoute depuis la médiathèque** : Écouter le début, la fin d'intro ou la fin d'un élément en pré-écoute avant de le charger.
- **MED-07** (Cx 3) **Analyse des fichiers en tâche de fond** : Lecture des tags, loudness, silences et forme d'onde sans jamais bloquer l'interface ni le son.

## V1

- **MED-08** (Cx 4) **Éditeur de marqueurs avec forme d'onde** : Fenêtre d'édition avec forme d'onde zoomable, pré-écoute et placement des marqueurs à la souris / au tactile.
  - 💬 PO : J'aimerai que cette forme d'onde s'affiche aussi sur les lecteurs A/B
  - **Livré en 12b** : voir ADR-36. Fenêtre **Marqueurs…** de la médiathèque, forme d'onde zoomable (1 ms par pixel), bande de forme d'onde sur les lecteurs A/B.
- **MED-09** (Cx 2) **Détection automatique des silences** : Placement automatique du cue in / cue out en coupant les silences de début et de fin (réglable en dB).
  - 💬 PO : Possibilité de mettre en boucle le cun-in jusqu'à que l'animateur arrete de parler
- **MED-10** (Cx 3) **Normalisation loudness EBU R128** : Analyse du volume perçu (LUFS) à l'import, gain stocké en base et appliqué à la lecture (non destructif). Fini les jingles qui hurlent.
- **MED-11** (Cx 2) **Dossiers surveillés** : Ajout automatique en base des nouveaux fichiers déposés dans un dossier (ex : dossier pubs de la semaine).
  - **Livré en 15b** : dossiers configurables par catégorie, vérifiés au démarrage puis surveillés, avec reprise après indisponibilité.
- **MED-12** (Cx 2) **Détection des fichiers manquants** : Signalement des entrées dont le fichier a été déplacé ou supprimé, avec outil de réassociation.
  - **Livré en 15c** : état dans la liste, filtre « Fichiers manquants » et réassociation sans perdre les affectations du titre.
- **MED-13** (Cx 2) **Dates de validité** : Date de début / fin de diffusion (pubs, annonces d'événements) : l'élément est grisé et non diffusable hors période.
  - **Livré en 15b** : jours locaux et inclusifs, bornes facultatives. En mode Auto, le conducteur saute un titre hors période. Une diffusion en cours arrive à son terme et la pré-écoute reste disponible.
- **MED-14** (Cx 1) **Notes animateur par titre** : Anecdote, info sur l'artiste, prononciation… affichées à l'animateur quand le titre passe.
  - **Livré en 18a** : note de 4 000 caractères au plus, saisie par **Note animateur…** dans la médiathèque ou directement dans la colonne régie. Elle suit le dernier titre lancé sur les lecteurs A/B (ADR-53).
- **MED-15** (Cx 1) **Historique de diffusion par élément** : Compteur de passages, date de dernière diffusion, consultable dans la fiche.
- **MED-16** (Cx 2) **Étiquettes libres** : Plusieurs étiquettes par élément (FR, slow, été, Noël, dédicace…) utilisables en recherche et en filtre.
- **MED-17** (Cx 1) **Année et décennie automatiques** : Décennie calculée depuis l'année (80s, 90s, 2000s, 2010s) : filtre direct pour l'émission Flashback.
- **MED-18** (Cx 2) **Glisser depuis l'Explorateur Windows** : Un fichier glissé depuis Windows dans le conducteur ou une cartouche est importé à la volée.
  - **Livré en 15b** : dépôt de fichiers dans le conducteur, dans l'ordre reçu, ou d'un fichier sur une cartouche.
- **MED-19** (Cx 3) **Contrôle des fichiers à l'import** : Détection des fichiers corrompus, tronqués ou de qualité trop faible, avec rapport d'import.
  - **Livré en 15c** : contrôle au décodage, refus des fichiers illisibles et rapport détaillé. Les seuils de qualité déclenchent un avertissement.

- **MED-29** (Cx 2) **Tags audio enrichis et affichage studio** : À l’import, lire aussi les numéros et totaux de piste et de disque, l’artiste de l’album, le compositeur, le BPM renseigné dans le fichier et le commentaire. La fiche de la médiathèque affiche les valeurs disponibles. Les lecteurs A/B affichent l’artiste au-dessus du titre, le cart wall sous le titre. Le conducteur et le cartoucheur reprennent les mêmes champs. Si le titre manque, utiliser le nom du fichier.

- **MED-20** (Cx 3) **Détection BPM** : Calcul automatique du tempo (affiché comme sur la vidéo), utile pour les enchaînements.
  - **Livré en 21c** : voir ADR-58. Détection pendant l'analyse de fond, bouton **Détecter le BPM** sur la sélection, tag du fichier prioritaire, valeur détectée repérée par « ~ ». Affiché dans la liste, la fiche, les lecteurs A/B, le cartoucheur et le cart wall.
- **MED-21** (Cx 2) **Pochettes** : Récupération / affichage de la pochette de l'album dans le lecteur en cours.
  - **Livré en 21c** : voir ADR-58. Image des tags ou `cover.jpg` / `folder.jpg` du dossier, miniature de 256 px, affichée en grand à gauche du titre dans le bloc Titre en cours et les lecteurs A/B, à droite des textes du cartoucheur et des cases du cart wall (plus petite). Pas de recherche en ligne.
- **MED-22** (Cx 2) **Métadonnées droits** : ISRC, label, compositeur, pour faciliter les déclarations SACEM / SCPP / SPPF.
  - **Livré en 21c** : voir ADR-58. ISRC et label lus des tags, compositeur déjà lu (MED-29), fenêtre **Droits…** pour les corriger, affichés dans la fiche. L'export CSV (MED-24, livré en 21f) les contient ; l'export pour les déclarations viendra avec STA-04.
- **MED-23** (Cx 3) **Détection des doublons** : Repérage des titres importés en double (même artiste + titre, ou même empreinte audio).
  - **Livré en 21d** : voir ADR-59. Fenêtre **Doublons et versions…** (même artiste et titre, ou même enregistrement par la forme d'onde de l'analyse), bouton « Pas un doublon », avertissement « doublon probable » dans le rapport d'import. Signalement seulement : aucune suppression ni fusion.
- **MED-24** (Cx 2) **Import / export CSV** : Export de la médiathèque ou d'une sélection, import en masse de métadonnées.
  - **Livré en 21f** : voir ADR-61. Boutons **Exporter en CSV…** (sélection, ou tout si rien n'est sélectionné) et **Importer un CSV…** (aperçu des changements, puis application en une transaction, mode Admin requis). L'import met à jour les titres existants, associés par chemin puis par identifiant ; une cellule vide ne change rien et il ne crée aucun titre.
- **MED-25** (Cx 2) **Filtres sauvegardés** : Recherches enregistrées (ex : « 80s francophones rapides ») rappelables d'un clic.
  - **Livré en 21e** : voir ADR-60. Liste **Filtres enregistrés** dans la médiathèque, **Enregistrer le filtre…** et **Supprimer le filtre** (avancés), partagés par tous les animateurs. Un filtre garde le texte, l'étiquette, la décennie, les fichiers manquants et un tempo min / max (nouveaux champs BPM min et BPM max).
- **MED-26** (Cx 3) **Recherche tolérante aux fautes** : Trouver « Milène Farmer » ou « desenchante » sans orthographe exacte.
  - **Livré en 21e** : voir ADR-60. Jusqu'à 2 fautes selon la longueur du mot, plus la prononciation française ; les réponses exactes passent avant les approchées, dans la médiathèque et le sélecteur du cartoucheur.
- **MED-27** (Cx 2) **Versions d'un même titre** : Radio edit, version longue, remix regroupés sous un même titre.
  - **Livré en 21d** : voir ADR-59. Regroupement manuel (**Regrouper en versions**, **Dégrouper**) et suggestions par la mention de version du titre, colonne Version dans la liste, autres versions dans la fiche.
- **MED-28** (Cx 2) **Import de playlists M3U / PLS** : Charger une playlist existante dans le conducteur ou en masse dans la médiathèque.
  - **Livré en 21f** : voir ADR-61. Boutons **Playlist vers le conducteur…** (ajout en fin de conducteur, dans l'ordre) et **Playlist vers la médiathèque…** (import en masse dans la catégorie sélectionnée). M3U, M3U8 et PLS ; chemins relatifs résolus depuis la playlist ; fichiers absents, formats non pris en charge et adresses réseau signalés dans un rapport, sans échec.
