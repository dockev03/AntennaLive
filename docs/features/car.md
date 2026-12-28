# CAR : Cartoucheur

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **CAR-01** (Cx 3) **Cartouches indépendantes (4 à 8)** : Gros lecteurs indépendants avec compteur grand format, chargés à la volée (interview, chronique, pub, élément enregistré).
- **CAR-02** (Cx 2) **Chargement par glisser-déposer / recherche** : Depuis la médiathèque ou par recherche rapide directement sur le 24".
- **CAR-03** (Cx 2) **Une sortie par cartouche** : Chaque cartouche sort sur sa propre voie USB → sa propre tranche X32.
- **CAR-04** (Cx 2) **Fader start par cartouche** : La montée du fader X32 affecté lance la cartouche, la descente l'arrête / la met en pause. *Livré en 06b (ADR-23) : la descente met en pause, remonter reprend. La cartouche doit avoir été chargée, donc la fenêtre Cartoucheur ouverte au moins une fois depuis le démarrage.*
- **CAR-05** (Cx 1) **Alertes de fin** : Compteur orange à 10 s de la fin, rouge à 3 s, réglables. *Livré en 05b (ADR-21) : seuils propres au cartoucheur, rouge clignotant désactivable.*
- **CAR-06** (Cx 1) **Bouton lecture de secours** : Lancement tactile si le fader start ne répond pas. *Livré en 05b (ADR-21) : le bouton Lecture existant, grand et identifiable.*

## V1

- **CAR-07** (Cx 2) **File d'attente par cartouche** : Plusieurs éléments empilés'sur une même cartouche, joués'l'un après'l'autre. *Livré en 17c (ADR-51) : 10 éléments au plus derrière le titre courant ; déposer sur une cartouche chargée, même en lecture, ajoute à la file ; bouton File (N) pour voir, ajouter, monter, descendre, retirer.*
- **CAR-08** (Cx 1) **Chargement automatique du suivant** : En fin de lecture, la cartouche charge l'élément suivant de sa file ou s'éjecte. *Livré en 17c (ADR-51) : le suivant se charge et attend ; avec Enchaîner (par cartouche) il part seul. Le dernier élément d'une file éjecte la cartouche ; un titre sans file reste PRÊT. Éjecter à la main passe au suivant.*
- **CAR-09** (Cx 1) **Mode boucle par cartouche** : Répéter un élément (bed d'interview, ambiance) jusqu'à l'arrêt. *Livré en 17c (ADR-51) : bouton Boucle par cartouche, titre relancé à chaque fin (quelques dizaines de ms de silence), la file n'est pas consommée.*

- **CAR-10** (Cx 4) **Enregistreur rapide** : Enregistrer une entrée (appel, intervention) en un clic et la recharger aussitôt dans une cartouche pour rediffusion. *Livré en 23d (ADR-92) pour les entrées audio Windows : bouton Enregistrer du Cartoucheur, 10 minutes au plus, rangement dans la catégorie « Enregistrements » et chargement dans la première cartouche vide, sans lancement. L'entrée X-USB par ASIO reste à ajouter avec la console.*
