# AZC : AzuraCast

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **AZC-01** (Cx 1) **Mode autonome** : Toutes les fonctions marchent sans AzuraCast : l'intégration est un module activable.

## V1

- **AZC-02** (Cx 2) **Affichage Now Playing AzuraCast** : Lecture de l'API AzuraCast : ce qui passe sur le H24, auditeurs connectés, prochain titre.
- **AZC-03** (Cx 4) **Synchronisation de la médiathèque** : Import des titres depuis la médiathèque AzuraCast (API ou dossier partagé) pour éviter la double saisie.
- **AZC-04** (Cx 2) **Envoi des métadonnées en direct** : Pendant le direct, le titre en cours est envoyé à AzuraCast / Icecast (affichage sur le site et les applis).
- **AZC-05** (Cx 3) **Prise / rendu d'antenne** : Bascule H24 → direct et retour, avec rappel visuel de l'heure de rendu d'antenne.
- **AZC-06** (Cx 2) **Contrôle de prise d'antenne** : Vérifie que le direct est bien reçu par AzuraCast (DJ connecté) et alerte sinon.
- **AZC-12** (Cx 3) **Écoute du retour antenne H24** : Écoute à la demande du flux public AzuraCast sur la sortie casque PFL ou une paire de sorties dédiée affectée à une tranche X32 choisie pour le monitoring studio. Le retour est exclu du mix programme et de tous les bus qui alimentent l'encodeur. Si la sortie d'écoute est indisponible, le retour se coupe. Le voyant de réception audio s'appuie sur le décodage effectif du flux, indépendamment de l'état de l'API Now Playing. Une alerte visuelle signale la perte du flux pendant l'écoute, sans impact sur le direct. La recette sur X32 vérifie l'absence du retour à l'entrée de l'encodeur, y compris avec le fader de la tranche ouvert.
  - **Déclenchement** : la montée du fader de la tranche dédiée au-dessus du seuil déclenche la connexion au flux. Le retour devient audible après la mise en tampon. Redescendre sous le seuil coupe le retour studio et arrête la lecture si le PFL est inactif. Le PFL peut lancer ou maintenir l'écoute au casque indépendamment de la position du fader.
  - **État au démarrage** : afficher « Connexion en cours » pendant l'ouverture du flux et la mise en tampon initiale. À la réception de l'audio décodé, allumer le voyant de réception. Si la connexion initiale échoue, afficher un échec de connexion. L'alerte de perte du flux s'applique après le début de la réception audio.
  - **Livré en 16d** (ADR-48) : flux saisi dans **Réglages → Liaisons → Intégrations → Retour H24…** avec la tranche d'écoute et sa paire X-USB (29/30 par défaut). Le PFL d'un titre coupe le retour. Après une perte, nouvel essai toutes les 5 s tant que l'écoute est demandée. Sans X-USB, le retour ne passe qu'au casque PFL.

- **AZC-08** (Cx 3) **Remontée de l'historique du direct** : Les titres joués en direct apparaissent dans l'historique et les statistiques AzuraCast.
- **AZC-10** (Cx 3) **Envoi des nouveaux médias vers AzuraCast** : Un média importé dans AntennaLive peut être envoyé dans la médiathèque AzuraCast (H24).
  - **Livré en 25b** (ADR-78) : médiathèque → sélection → **Envoyer vers AzuraCast…** (mode Admin, jamais en direct). Lier le dossier `antennalive` à une playlist dans AzuraCast pour la diffusion. ⚠️ À valider sur une vraie instance.
- **AZC-11** (Cx 2) **Grille H24 visible** : Affichage des playlists programmées dans AzuraCast autour de l'émission.

## Hors périmètre et décisions ouvertes

- **AZC-07** (Cx 4) **[Plus tard]** **Encodeur intégré (live DJ)** : Le logiciel se connecte lui-même comme « Streamer/DJ » AzuraCast (MP3/AAC), sans BUTT à côté.
- **AZC-09** (Cx 2) **[Non]** **Requêtes auditeurs** : Affichage des demandes de titres faites sur le site AzuraCast.
