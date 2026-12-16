# Interface (d'après la maquette)

Trois zones : **34" gauche** = conducteur, **34" droite** = cart wall, **24"** = cartoucheur/régie. Médiathèque ouvrable depuis partout. Thème sombre, tactile (PER-02), couleur par catégorie partout.

## Barre supérieure (34")
Logo · nom station · « Studio 1 · Émission X » · sélecteur de mode **Manuel / Assisté / Auto** (CON-06) · voyants d'état `X32 connectée`, `AzuraCast · Direct`, `OnAir-Desk` · compteur jusqu'à la prochaine heure fixe (CON-15) · **ON AIR mm:ss** (X32-04/ANI-02) · horloge.

## 34" gauche : Conducteur
- **Lecteur A (en cours)** : titre, artiste · année · catégorie · BPM, compteur d'intro (`INTRO 0:08`), restant (`02:14.6`), écoulé, barre/forme d'onde avec marqueurs *Fin d'intro* et *Point d'enchaînement*, info `X32 · tranche 9 · fader start`.
- Le temps restant du titre en cours devient orange puis rouge. Le panneau **Alertes de fin de titre** enregistre les deux seuils en secondes entières. Par défaut, l'orange s'affiche à 10 s et le rouge à 3 s.
- **Lecteur B (suivant)** : titre, intro, durée, état `PRÊT · ENCHAÎNE AUTO`.
- **Liste** colonnes `HEURE | TYPE | TITRE/ARTISTE | INTRO | DURÉE | ENCHAÎNEMENT` (Auto/Stop/Fondu/Coupe sèche, puis Fixe dure pour les heures fixes). Types : JINGLE, MUSIQUE, MICRO, CHRONIQUE, HEURE FIXE, PUB. Ligne heure fixe mise en évidence (« coupe ce qui joue »).
- La médiathèque propose **Ajouter au conducteur** pour la sélection. **Lancer le suivant** lance la prochaine ligne ou reprend le titre en pause. Le signe ≈ indique une heure dont le départ dépend d'une intervention de l'animateur.
- Sous la liste, **Durée restante** et **Fin prévue** s'appuient sur les heures de passage et la durée utile du dernier titre. Lorsqu'il ne reste que le titre en cours, elles suivent sa position de lecture. La fin prévue porte le signe ≈ si elle dépend d'un départ manuel ou d'une reprise.
- Avec la médiathèque et le conducteur visibles côte à côte, faire glisser un titre vers le haut ou le bas d'une ligne pour l'insérer avant ou après, ou sous la liste pour l'ajouter à la fin. Le même geste déplace une ligne à venir dans le conducteur, à la souris ou au tactile. **Mettre en tête** et **Retirer du conducteur** agissent sur la ligne sélectionnée parmi les titres à venir. Un départ déjà engagé reste acquis. Si le nouveau suivant est encore en préparation au point d'enchaînement, il peut partir plus tard.
- Les lignes jouées restent grisées en haut du conducteur. Glisser une ligne jouée dans les titres à venir, ou à la fin du conducteur, insère une nouvelle occurrence avec le même mode d'enchaînement et conserve la ligne d'origine.
- **Pré-écoute PFL** lit la plage cue in à cue out de la ligne sélectionnée sur la paire Preview X-USB. La médiathèque partage cette paire pour ses extraits. **Arrêter la PFL** agit sur la lecture demandée depuis la même fenêtre. Le PFL est indisponible en WASAPI.
- Pied : boutons `Médiathèque`, `+ Stop`, `+ Micro`, `Charger conducteur OnAir-Desk` (OAD-08).

## 34" droite : Cart wall
- Onglets de pages : Jingles, Beds, Effets, Émission <nom>, Pubs, Habillage ; « Page 1/3 · Profil : <animateur> ».
- Grille 6 colonnes × 4 rangées, bouton = type + n°, libellé, durée, état (PRÊT/JOUE), badge BOUCLE ; case vide « glisser un son ».
- Pied : voies **A–D** avec leur sortie (`USB 11-12`…`17-18`) (CW-07).
- **Étape 04a** : le cart wall s'ouvre depuis le bouton **Cart wall** de la fenêtre principale (fenêtre séparée, déplaçable sur le 34" droit à l'étape 07a). Onglets de pages, grille réglable de 1 à 8 colonnes et rangées (6 × 4 par défaut) dans le panneau **Pages et grille**, où l'on ajoute, renomme et supprime les pages. Un appui sur une case pleine la lance en one-shot sur la voie A, ce qui remplace le son en cours. **Stop** coupe la voie. Une case affiche son numéro, son titre, la durée puis le temps restant, la couleur de sa catégorie, PRÊT ou JOUE, et une barre de progression. Elle devient rouge à la lecture et d'un rouge plus vif en fin de lecture. La lecture exige la sortie X-USB active.
- **Affectation provisoire (jusqu'au glisser-déposer de 04b)** : cocher **Mode affectation**, toucher une case, puis cliquer **Affecter au cart wall** dans la médiathèque avec un seul titre sélectionné. Dans ce mode, un appui sélectionne la case au lieu de la lancer.

## 24" : Cartoucheur + régie
- En-tête : `CARTOUCHEUR · 6 cartouches · fader start X32 actif`, ON AIR, horloge.
- 2×3 cartouches : n°, catégorie, `X32 · CH 13..18`, état (À L'ANTENNE / FIN DANS 0:12 / PRÊT / VIDE), titre, temps, boutons `Lecture|Pause · PFL · Éject.`, file d'attente (« Ensuite : … », CAR-07).
- Colonne régie : messages OnAir-Desk avec « Vu » (OAD-12), **CHRONO** et **AVANCE/RETARD** (ANI-04, CON-20), **NOTES D'ÉMISSION** (ANI-05), **NOTE TITRE EN COURS** (MED-14).
- Pied : `H24 AZURACAST · REPREND À 23:00`, état en ligne, prochain titre H24, auditeurs (AZC-02/05).

## Principes
- Infos critiques (restant, ON AIR, heure fixe) lisibles à 2 m ; alertes de fin par couleur/clignotement (CAR-05).
- Glisser-déposer universel : médiathèque/Explorateur → conducteur, bouton, cartouche.
- Disposition fenêtre/écran sauvegardée (PER-05).
