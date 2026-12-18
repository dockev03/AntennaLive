# Interface (d'après la maquette)

Trois zones : **34" gauche** = conducteur, **34" droite** = cart wall, **24"** = cartoucheur/régie. Médiathèque ouvrable depuis partout. Thème sombre, tactile (PER-02), couleur par catégorie partout.

## Barre supérieure (34")
Logo · nom station · « Studio 1 · Émission X » · sélecteur de mode **Manuel / Assisté / Auto** (CON-06) · voyants d'état `X32 connectée`, `AzuraCast · Direct`, `OnAir-Desk` · compteur jusqu'à la prochaine heure fixe (CON-15) · **ON AIR mm:ss** (X32-04/ANI-02) · horloge.

- **Livré en 06a** : voyant X32 toujours visible en haut à droite de la fenêtre principale (DÉSACTIVÉE, RECHERCHE…, CONNECTÉE, HORS LIGNE, texte et couleur). Un appui ouvre **Console X32** : activation, adresse IP (vide = recherche automatique), tranche de chaque lecteur du conducteur et de chaque cartouche, seuil commun des faders.
- **Livré en 06b** : bandeau micro en haut à gauche de la fenêtre principale et en tête du cartoucheur : `ON AIR mm:ss` sur fond rouge, `MICRO FERMÉ`, ou `MICRO : ÉTAT INCONNU` si la console ne répond pas. Il est masqué quand la X32 est désactivée ou sans tranche micro. Chaque lecteur A/B et chaque cartouche affiche sa tranche et la position du fader (`X32 · tranche 9 · fader levé`). En lecture avec le fader baissé, donc inaudible, ce texte est mis en évidence. **Console X32** gagne la case **Fader start actif**, les tranches micro et un avertissement si deux lecteurs sont sur des tranches liées.

## 34" gauche : Conducteur

- **Livré en 08a.** Le panneau replié **Outils → Intégrations** configure AzuraCast et OnAir-Desk. Le bandeau affiche **AZURACAST · AUTONOME** par défaut. Le voyant **ONAIR-DESK** porte l'état de sa liaison. Le badge **MODE DÉGRADÉ** signale que le mixage interne remplace une X-USB absente (ADR-29).
- **Lecteur A (en cours)** : titre, artiste · année · catégorie · BPM, compteur d'intro (`INTRO 0:08`), restant (`02:14.6`), écoulé, barre/forme d'onde avec marqueurs *Fin d'intro* et *Point d'enchaînement*, info `X32 · tranche 9 · fader start`.
- Le temps restant du titre en cours devient orange puis rouge. Le panneau **Alertes de fin de titre** enregistre les deux seuils en secondes entières. Par défaut, l'orange s'affiche à 10 s et le rouge à 3 s.
- **Lecteur B (suivant)** : titre, intro, durée, état `PRÊT · ENCHAÎNE AUTO`.
- **Liste** colonnes `HEURE | TYPE | TITRE/ARTISTE | INTRO | DURÉE | ENCHAÎNEMENT` (Auto/Stop/Fondu/Coupe sèche, puis Fixe dure pour les heures fixes). Types : JINGLE, MUSIQUE, MICRO, CHRONIQUE, HEURE FIXE, PUB. Ligne heure fixe mise en évidence (« coupe ce qui joue »).
- La médiathèque propose **Ajouter au conducteur** pour la sélection. **Lancer le suivant** lance la prochaine ligne ou reprend le titre en pause. Le signe ≈ indique une heure dont le départ dépend d'une intervention de l'animateur.
- Sous la liste, **Durée restante** et **Fin prévue** s'appuient sur les heures de passage et la durée utile du dernier titre. Lorsqu'il ne reste que le titre en cours, elles suivent sa position de lecture. La fin prévue porte le signe ≈ si elle dépend d'un départ manuel ou d'une reprise.
- Avec la médiathèque et le conducteur visibles côte à côte, faire glisser un titre vers le haut ou le bas d'une ligne pour l'insérer avant ou après, ou sous la liste pour l'ajouter à la fin. Le même geste déplace une ligne à venir dans le conducteur, à la souris ou au tactile. **Mettre en tête** et **Retirer du conducteur** agissent sur la ligne sélectionnée parmi les titres à venir. Un départ déjà engagé reste acquis. Si le nouveau suivant est encore en préparation au point d'enchaînement, il peut partir plus tard.
- Les lignes jouées restent grisées en haut du conducteur. Glisser une ligne jouée dans les titres à venir, ou à la fin du conducteur, insère une nouvelle occurrence avec le même mode d'enchaînement et conserve la ligne d'origine.
- **Pré-écoute PFL** lit la plage cue in à cue out de la ligne sélectionnée sur la paire Preview X-USB. La médiathèque partage cette paire pour ses extraits. **Arrêter la PFL** agit sur la lecture demandée depuis la même fenêtre. En mixage interne, le PFL sort sur la carte du casque (10b).
- **Livré en 10b** : le panneau replié **Cartes du mixage interne**, en tête des réglages de droite, choisit la carte du programme, celle du casque et celle de secours. **Actualiser** relit les cartes de Windows ; une carte absente garde son nom suivi de « (absente) ». Une sortie choisie deux fois est refusée avec la raison. Sous le niveau du programme, une ligne nomme la carte du programme et l'état du casque : `CASQUE · <carte>`, `CASQUE : SECOURS · <carte>` (orange), `CASQUE ABSENT` ou `CASQUE REFUSÉ` (rouge). Les boutons PFL du conducteur et de la médiathèque sont grisés sans sortie de pré-écoute, avec la raison affichée à côté.
- **Livré en 11a** : le nom du conducteur ouvert et le bouton **Conducteurs…** sont sur la ligne du mode. La fenêtre liste les conducteurs enregistrés, les plus récents d'abord : nouveau, ouvrir, renommer, dater, dupliquer (lignes à jouer), supprimer (avec confirmation, jamais celui qui est ouvert). L'enregistrement est automatique ; seul un échec s'affiche. Boutons **+ Stop**, **+ Micro**, **+ Note**, **+ Commentaire** : ajout après la ligne à venir sélectionnée, sinon à la fin. **Modifier** change le texte et la durée. Étiquettes `STOP` (rouge), `MICRO` (orange), `NOTE`, `PRÉPA` et `ABSENT` (titre disparu de la médiathèque). La case **Commentaires** masque les lignes `PRÉPA`.
- **Livré en 11a bis** : dans **Conducteurs…**, **Exporter…** enregistre le conducteur sélectionné en JSON. **Importer…** crée et sélectionne une copie à jouer. Lorsque le média est introuvable, choisir le fichier audio local ou annuler pour laisser la ligne ABSENT. Cliquer sur **Ouvrir** pour charger la copie.
- **Livré en 11b** : **Heure fixe…** cale le titre à venir sélectionné (HH:MM ou HH:MM:SS, dure ou souple) ou retire son heure. La ligne passe sur fond rouge avec l'étiquette `FIXE 18:00:00` ou `SOUPLE 18:00:00`. Les lignes qui ne passeront pas affichent « saut prévu » à la place de l'heure, puis `SAUTÉ` une fois l'heure passée. Le bandeau des trois écrans montre l'élément, le temps restant et l'écart prévu (« 1:20 de trop », « 0:40 à combler »), ou « en retard » si l'heure est passée. Les fonds de ligne par état (07c), masqués jusque-là par la couleur du tableau, sont visibles.
- Pied : boutons `Médiathèque`, `+ Stop`, `+ Micro`, `Charger conducteur OnAir-Desk` (OAD-08).

## 34" droite : Cart wall
- Onglets de pages : Jingles, Beds, Effets, Émission <nom>, Pubs, Habillage ; « Page 1/3 · Profil : <animateur> ».
- Grille 6 colonnes × 4 rangées, bouton = type + n°, libellé, durée, état (PRÊT/JOUE), badge BOUCLE ; case vide « glisser un son ».
- Pied : voies **A–D** avec leur sortie (`USB 11-12`…`17-18`) (CW-07).
- **Étape 04a** : le cart wall s'ouvre depuis le bouton **Cart wall** de la fenêtre principale (fenêtre séparée, déplaçable sur le 34" droit à l'étape 07a). Onglets de pages, grille réglable de 1 à 8 colonnes et rangées (6 × 4 par défaut) dans le panneau **Pages et grille**, où l'on ajoute, renomme et supprime les pages. Un appui sur une case pleine la lance sur la voie A selon son mode (étape 04b ci-dessous) et remplace le son en cours avec un fondu. **Stop** arrête la voie avec le même fondu. Une case affiche son numéro, son titre, la durée puis le temps restant, la couleur de sa catégorie, PRÊT ou JOUE, et une barre de progression. Elle devient rouge à la lecture et d'un rouge plus vif en fin de lecture. La lecture exige la sortie X-USB active.
- **Étape 04b** : chaque case a un **mode**, enregistré avec la case et conservé quand on change son son. Le menu contextuel de la case (clic droit, appui long au tactile) propose les quatre modes et **Vider la case**. Une case en boucle porte en permanence le badge **BOUCLE** ; sa barre et son temps restant portent sur le tour en cours.

  | Mode | Case à l'arrêt | Appui pendant la lecture de la case |
  |---|---|---|
  | One-shot (défaut) | joue une fois | ignoré |
  | Boucle | joue en boucle | arrête avec fondu |
  | Toggle | joue une fois | arrête avec fondu |
  | Redémarrage | joue une fois | repart du début, l'ancien son s'éteint en fondu |

- **Fondu à l'arrêt** : **Stop**, le second appui (toggle, boucle) et le remplacement par un autre son font un fondu au lieu d'une coupe sèche. Durée réglable dans **Pages et grille** (**Fondu à l'arrêt (ms)**, 300 ms par défaut, de 0 à 5000 ms, 0 = coupe sèche), enregistrée dans les réglages locaux. Le nouveau son démarre à pleine puissance pendant que l'ancien descend.
- **Affectation par glisser-déposer** : faire glisser un titre de la médiathèque sur une case l'affecte (souris et tactile). La case survolée est surlignée. Une case en cours de lecture ne peut être ni remplacée ni vidée : un message l'indique dans la barre d'état. Le mode affectation et le bouton **Affecter au cart wall** de 04a n'existent plus.

## 24" : Cartoucheur + régie
- En-tête : `CARTOUCHEUR · 6 cartouches · fader start X32 actif`, ON AIR, horloge.
- 2×3 cartouches : n°, catégorie, `X32 · CH 13..18`, état (À L'ANTENNE / FIN DANS 0:12 / PRÊT / VIDE), titre, temps, boutons `Lecture|Pause · PFL · Éject.`, file d'attente (« Ensuite : … », CAR-07).
- **Livré en 05a** : fenêtre « Cartoucheur » ouverte depuis la fenêtre principale. 6 cartouches par défaut (4 à 8, réglage local sous **Réglages**), en 3 colonnes. Chaque carte montre le numéro, la couleur de catégorie, la paire USB (`USB 13/14`), l'état (VIDE, PRÊT, À L'ANTENNE, EN PAUSE, NON CHARGÉE), le titre, l'artiste, le restant au dixième en grand format et une barre de progression. Boutons **Lecture/Pause**, **Éject.** et **Charger…**. Une cartouche arrivée au bout revient à PRÊT. Chargement par glisser-déposer depuis la médiathèque (souris et tactile) ou par **Charger…** (recherche par titre, artiste, catégorie, année ; 50 résultats au plus). Une cartouche en lecture ou en pause ne peut pas être remplacée : l'éjecter d'abord. Une cartouche en lecture ne peut pas être éjectée. Hors sortie X-USB, la lecture est indisponible. **Livré en 05b** : alertes de fin (CAR-05) : à 10 s de la fin le libellé devient `FIN DANS 0:12` et le compteur passe sur fond orange, à 3 s sur fond blanc avec texte rouge, le rouge clignote à 2 Hz sur le bandeau (désactivable) ; seuils et clignotement réglables sous **Réglages** ; aucune alerte pour un fichier de 10 s ou moins. Lancement de secours (CAR-06) : le bouton **Lecture/Pause** fait 72 px de haut, glyphe et libellé en grand, vert à l'état PRÊT. **Livré en 06b** : tranche X32 et position du fader sous le numéro. Pas encore : PFL, file d'attente (CAR-07), colonne régie.
- Colonne régie : messages OnAir-Desk avec « Vu » (OAD-12), **CHRONO** et **AVANCE/RETARD** (ANI-04, CON-20), **NOTES D'ÉMISSION** (ANI-05), **NOTE TITRE EN COURS** (MED-14).
- Pied : `H24 AZURACAST · REPREND À 23:00`, état en ligne, prochain titre H24, auditeurs (AZC-02/05).

- **Livré en 07a** : au démarrage, la fenêtre principale prend la moitié gauche du 34", le cart wall la moitié droite et le cartoucheur le 24", en plein écran sur la zone de travail. Le bouton **Disposition** (en haut à droite) ouvre un menu à grandes touches : plein écran ou fenêtre (F11), **Replacer les fenêtres**, **Mémoriser la disposition**, **Réglages et routage** (masqués en plein écran), **Quitter l'application** (confirmation si la sortie est active). Un bandeau signale un écran absent ou retrouvé. La médiathèque s'ouvre en fenêtre sur le 24". Le cart wall gagne **Modes et cases** : en mode cases, un appui ouvre le menu de la case sans la lancer. Cibles tactiles de 48 au moins, 56 en antenne ; listes déplaçables au doigt, le glisser-déposer tactile demandant un appui maintenu. Le cartoucheur charge ses cartouches au démarrage, sa fenêtre ne fait que les afficher.

## Cible visuelle de l'étape 07c (habillage antenne)
Référence : studio d'une grande radio nationale (vidéo du PO, 16/12/2026). Captures du 17/12/2026 : l'appli est fonctionnelle mais ressemble à un outil de bureau, pas à un écran de diffusion.

Constats à corriger :
- Fenêtre principale : l'écran d'accueil (logo, activation audio) occupe tout le conducteur ; le voyant X32 est tronqué (`DÉSACTIVÉ` coupé).
- Cart wall : cases vides aussi présentes que les pleines, numéros et libellés petits ; l'erreur de sortie est un texte rouge sous la grille.
- Cartoucheur : cartes très hautes et vides, texte de 12 px perdu au milieu, boutons désactivés peu lisibles, barre de titre Windows blanche.

Cible :
- **Thème unique** (PER-04) : toutes les couleurs, polices et tailles dans un seul dictionnaire de ressources, plus aucune couleur en dur dans les fenêtres. Fond très sombre, accents saturés, chiffres en police à chasse fixe.
- **Bandeau supérieur commun** aux trois écrans : logo et nom de la station (PER-03), mode, voyants d'état, ON AIR, grande horloge `HH:MM:SS` lisible à 2 m.
- **Conducteur** : ligne entière colorée par état (jouée grisée, en cours verte avec progression, suivante, heure fixe rouge), couleur de catégorie en liseré, restant et intro en très gros. Activation audio et réglages hors de l'écran d'antenne (fenêtre ou panneau escamotable).
- **Cart wall** : grille dense, boutons en relief, case active rouge pleine avec barre de progression et restant au dixième, case vide discrète, voie A et sa sortie USB en pied. Les voies B à D relèvent de CW-07 (V1).
- **Cartoucheur** : cartes compactes, titre et restant en grand, état en pastille, boutons lisibles même désactivés.
- **États d'erreur** en voyants et bandeaux, pas en texte libre.
- Pas de nouveau paquet : styles et modèles WPF uniquement. L'étape a été coupée : 07c (thème, charte, bandeau, conducteur) et 07d (cart wall, cartoucheur, migration des dernières fenêtres).

- **Livré en 07b** : le bandeau supérieur commun (`StudioBanner`) occupe le haut de la fenêtre principale, du cart wall et du cartoucheur : ON AIR et compteur de parole, état du secours, grande horloge, bouton **PANIQUE** (appui long 1,5 s). Ses couleurs et sa police viennent de `Theme.Banner.xaml` ; l'étape 07c les rebranche sur le thème unique et y ajoute le logo, le mode et les voyants d'état.

- **Livré en 07c** : thème unique `Theme.xaml` (ADR-26) et charte `station.json` (PER-03). Le bandeau gagne une première ligne : logo et nom de la station, mode du conducteur, voyants AUDIO, X32, AZURACAST et ONAIR-DESK (état en texte, couleur en renfort), pastille MODE DÉGRADÉ en sortie de secours. Le conducteur : lignes colorées par état (jouée grisée, en cours verte avec progression dans la cellule du titre, suivante en bleu), liseré de catégorie, restant en 48 et intro en 32 sur la bande de lecture, lecteurs A et B côte à côte, erreurs en bandeau. L'activation audio tient sur une ligne ; le lecteur manuel, les fondus, les seuils d'alerte et la déconnexion sont dans le panneau replié **Réglages et outils**. Les accès Médiathèque, Cart wall, Cartoucheur et Console X32 sont en haut de la fenêtre principale. **Pas encore** : ligne à heure fixe rouge (CON-13), mode Autonome (08a).

- **Livré en 07d** : cases du cart wall mises en relief, cases vides atténuées, case en lecture rouge avec progression et restant au dixième. Le pied indique la paire USB configurée pour la voie A. Le cartoucheur présente des cartes compactes, un titre et un compteur agrandis, une pastille d’état et des actions lisibles. Les deux écrans signalent l’indisponibilité de la sortie dans un bandeau. La médiathèque, la fenêtre X32 et les dialogues de catégories, de marqueurs et de choix d’un média utilisent le thème sombre commun.
- **Livré en 10a** (ADR-29) : vumètre stéréo (gauche au-dessus de droite) sur les lecteurs A et B, la voie du cart wall et chaque cartouche. En mixage interne, une barre **PROGRAMME** et son voyant **SAT** restent visibles sous les accès de la fenêtre principale. Couleurs : vert, orange dès -9 dB, rouge dès -1 dB.

## Principes
- Infos critiques (restant, ON AIR, heure fixe) lisibles à 2 m ; alertes de fin par couleur/clignotement (CAR-05).
- Glisser-déposer universel : médiathèque/Explorateur → conducteur, bouton, cartouche.
- Disposition fenêtre/écran sauvegardée (PER-01 : positions mémorisées ; PER-05 : choix du module par écran et ratio du 34" réglables, V1).
