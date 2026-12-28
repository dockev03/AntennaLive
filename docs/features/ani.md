# ANI : Outils direct / animateur

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **ANI-01** (Cx 1) **Horloge studio grand format** : Heure en grand (secondes incluses), toujours visible.
- **ANI-02** (Cx 1) **Compteur de prise de parole** : Durée du micro ouvert en cours, remise à zéro automatique à la fermeture.
- **ANI-03** (Cx 2) **Bouton panique** : Un appui long : arrêt propre de tout et lancement de la playlist de secours.

**Livré en 07b** (ADR-25) : ANI-01, ANI-02 et ANI-03 dans le bandeau supérieur commun des trois écrans (`StudioBanner`). Horloge `HH:MM:SS` en heure locale. Compteur de parole : le `ON AIR mm:ss` de X32-04 en grand format. Panique : appui long de 1,5 s (anneau de progression, souris, tactile ou barre d'espace), fondu d'arrêt du cart wall (300 ms par défaut), puis titres de la catégorie **Secours** (et ses sous-catégories) en boucle aléatoire sur le lecteur A. Le bandeau affiche `SECOURS : titre` et un bouton **Arrêter le secours**. Catégorie absente ou vide : tout est arrêté et un message le dit.

**Livré en 18a** (ADR-53) : ANI-04 et ANI-05 dans la colonne régie du 24". Chrono libre ou minuteur (1, 5, 10 min ou durée libre de 1 à 180 min) avec Départ / Pause et Zéro ; le minuteur décompte, passe en orange dans les 10 dernières secondes puis en rouge avec un temps négatif une fois écoulé, sans son. Bloc-notes d'émission : un texte unique et persistant (20 000 caractères au plus), enregistré une seconde après la dernière frappe.

**Livré en 18b** (ADR-54) : ANI-07 et ANI-08 dans la colonne régie du 24", avec les règles et les seuils d'OnAir-Desk. **Séquence** : durée prévue de l'élément en cours sur A/B moins sa position ; orange dans les 15 dernières secondes, rouge avec `+mm:ss` en cas de dépassement, figé en pause, masqué quand rien ne joue ; sans durée prévue, seul le temps écoulé s'affiche. **Fin d'émission** : visible si le conducteur ouvert a une fin imposée. Temps restant (orange à 5 min, rouge à 1 min, « dépassée de » ensuite), fin estimée du conducteur, puis **à caser** (fin estimée avant la fin imposée) ou **à couper** (après), avec la mention « couper les lignes marquées suffit » quand les lignes à couper restantes couvrent l'excédent.

**Livré en 24d** (ADR-75) : ANI-11. Bouton **Incident…** dans la colonne régie : l'heure est prise au clic, le texte (500 caractères au plus) est saisi ensuite. Les 3 dernières notes restent affichées sous le bouton. Elles apparaissent à leur heure dans le journal de diffusion et dans son export CSV (source `Incident`). Une note ne se modifie ni ne se supprime ; rien n'est enregistré en répétition.

**Livré en 24e** (ADR-76) : ANI-10. **Réglages → Liaisons → Télécommande** active un serveur HTTPS local (désactivé par défaut) et affiche un code à usage unique pour associer une tablette à une page du cart wall. La tablette voit le conducteur et lance ou arrête les cases de cette page seulement. Accès de 12 h, ou sans échéance avec l'accord d'un Admin ; il se coupe d'un appui.

## V1

- **ANI-04** (Cx 1) **Chronomètre / minuteur** : Chrono libre et minuteur (ex : durée d'une interview).
- **ANI-05** (Cx 2) **Bloc-notes d'émission** : Texte libre du déroulé, lancements, infos invités, visible pendant le direct.
- **ANI-06** (Cx 3) **Enregistrement de l'émission** : Enregistrement de la sortie programme (via X32 USB) pour replay / podcast, découpage par heure.
- **ANI-07** (Cx 2) **Minuteur de séquence** : Temps restant de la séquence en cours par rapport à sa durée prévue, rouge en cas de dépassement.
- **ANI-08** (Cx 2) **Backtiming fin d'émission** : Temps restant jusqu'à l'heure de fin imposée et ce qu'il reste à caser ou couper.

- **ANI-10** (Cx 4) **Télécommande web / tablette** : Déclencher jingles et voir le conducteur depuis une tablette du réseau local (invité, co-animateur).
- **ANI-11** (Cx 2) **Main courante horodatée** : Notes d'incidents en direct, jointes au log de l'émission.

## Réécoute antenne (ajoutée le 28/12/2026)

- **ANI-12** (Cx 3) **Tampon antenne** : garder en continu les dernières heures du retour antenne. *Livré en 30a (ADR-93) : bandeau « Tampon antenne » du Cartoucheur (entrée, durée gardée de 30 min à 24 h, 4 h par défaut, place nécessaire), voyant actif, durée réduite, entrée perdue ou disque en défaut.*
- **ANI-13** (Cx 3) **Découpage et rediffusion** : choisir un passage du tampon sur la forme d'onde, le pré-écouter et l'envoyer dans une cartouche. *Livré en 30b (ADR-94) : bouton **Réécouter…** du bandeau « Tampon antenne », passage de 5, 15 ou 60 minutes, extrait de 10 minutes au plus envoyé dans la première cartouche vide sans la lancer.*
- **ANI-14** (Cx 3) **Archive du portail** : la même fenêtre lit aussi l'archive de l'antenne d'AzuraPortail (PIL-04 côté portail), pour un passage plus ancien ou H24. *Livré en 30c (ADR-95) : choix de la source (tampon local par défaut, archive si le studio est associé) et champ **Aller à** pour les deux sources.*

## Hors périmètre et décisions ouvertes

- **ANI-09** (Cx 4) **[Plus tard]** **Messages auditeurs** : Réception de messages (formulaire du site, etc.) affichés à l'animateur.
