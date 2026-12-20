# CON : Conducteur / Automation

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **CON-01** (Cx 3) **Deux lecteurs principaux (A / B)** : Le conducteur alterne entre deux lecteurs, chacun routé sur sa propre tranche X32 (comme les deux blocs de l'écran de gauche de la vidéo).
- **CON-02** (Cx 2) **Bandeau élément en cours** : Titre, artiste, temps écoulé / restant en grand, barre de progression, couleur de catégorie.
- **CON-03** (Cx 2) **Compteur d'intro** : Compte à rebours jusqu'au début du chant : l'animateur sait combien de temps il peut parler sur l'intro.
- **CON-04** (Cx 2) **Heure de passage estimée** : Heure prévue de diffusion de chaque élément, recalculée en continu.
- **CON-05** (Cx 3) **Modes d'enchaînement par élément** : Auto (enchaîne au segue), Stop (s'arrête après), Fondu, Coupe sèche. Repère visuel sur chaque ligne.
- **CON-06** (Cx 3) **Modes Manuel / Assisté / Auto** : Manuel : tout au fader ou au clic. Assisté : enchaîne jusqu'au prochain stop. Auto : déroule tout seul.
- **CON-07** (Cx 2) **Glisser-déposer et réorganisation** : Ajout depuis la médiathèque, déplacement des lignes, suppression, au tactile comme à la souris.
- **CON-08** (Cx 2) **Pré-écoute (PFL)** : Écouter un élément sur une sortie dédiée (casque / retour régie) sans passer à l'antenne.
- **CON-09** (Cx 1) **Mettre en tête** : Placer un élément en prochain à jouer en un geste.
- **CON-10** (Cx 1) **Compte à rebours de fin de titre** : Temps restant qui passe orange (bientôt) puis rouge (maintenant), même code couleur qu'OnAir-Desk.
- **CON-11** (Cx 1) **Durée totale et heure de fin** : Durée restante du conducteur et heure de fin prévue, recalculées en continu.
- **CON-12** (Cx 1) **Éléments déjà joués** : Lignes jouées grisées en haut de liste, rejouables par glisser-déposer.

## V1

- **CON-13** (Cx 2) **Éléments spéciaux dans le conducteur** : Lignes Stop, Micro (prise de parole prévue), Note texte, Commentaire de préparation.
- **CON-14** (Cx 4) **Heures fixes (dures / souples)** : Élément calé à heure précise (flash, pub, top horaire). Dure : coupe ce qui joue. Souple : attend la fin du titre.
- **CON-15** (Cx 2) **Compteur jusqu'à la prochaine heure fixe** : Compte à rebours rouge vers le prochain événement calé, avec alerte d'avance / de retard.
- **CON-16** (Cx 2) **Préparation d'émission à l'avance** : Conducteur sauvegardé (fichier ou base), chargé le jour du direct. Possibilité de le préparer depuis un autre PC.
- **CON-17** (Cx 2) **Log de diffusion (as-run)** : Journal horodaté de tout ce qui est réellement passé à l'antenne, export CSV (déclarations, statistiques).
- **CON-18** (Cx 1) **Élément obligatoire verrouillé** : Pub ou élément contractuel impossible à supprimer par erreur pendant le direct.
- **CON-19** (Cx 1) **Élément « à couper si ça déborde »** : Repère des éléments sacrifiables quand l'émission prend du retard (comme dans OnAir-Desk).
- **CON-20** (Cx 2) **Avance / retard** : Écart avec le conducteur prévu, affiché en permanence (+1:20 en orange).

- **CON-21** (Cx 4) **Modèles d'émission (horloges)** : Structure type d'une heure (jingle, 3 titres, pub, chronique…) pour générer un conducteur vierge rapidement.
- **CON-22** (Cx 5) **Génération automatique de playlist** : Remplissage d'un modèle selon des règles (catégorie, séparation artiste, rotation).
- **CON-23** (Cx 4) **Ajustement au temps (fit to time)** : Proposition de titres à retirer / ajouter pour tomber pile sur la prochaine heure fixe.
- **CON-24** (Cx 2) **Annuler / rétablir** : Annulation des dernières modifications du conducteur.
- **CON-25** (Cx 3) **Remplacement rapide d'un titre** : Proposition de titres de durée et de catégorie proches pour remplacer une ligne.
- **CON-26** (Cx 2) **Mode répétition** : Dérouler un conducteur hors antenne pour le chronométrer, sans toucher à l'antenne ni au log. Réalisé en 22e (ADR-66) : vrai moteur et vraie console, journal de diffusion, OnAir-Desk, webhooks et conducteur enregistré protégés, heure de départ modifiable.
- **CON-27** (Cx 2) **Impression / PDF du conducteur** : Version papier de secours du conducteur en cours.
