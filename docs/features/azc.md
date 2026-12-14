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

## V2

- **AZC-07** (Cx 4) **[Plus tard]** **Encodeur intégré (live DJ)** : Le logiciel se connecte lui-même comme « Streamer/DJ » AzuraCast (MP3/AAC), sans BUTT à côté.
- **AZC-08** (Cx 3) **Remontée de l'historique du direct** : Les titres joués en direct apparaissent dans l'historique et les statistiques AzuraCast.
- **AZC-09** (Cx 2) **[Non]** **Requêtes auditeurs** : Affichage des demandes de titres faites sur le site AzuraCast.
- **AZC-10** (Cx 3) **Envoi des nouveaux médias vers AzuraCast** : Un média importé dans AntennaLive peut être envoyé dans la médiathèque AzuraCast (H24).
- **AZC-11** (Cx 2) **Grille H24 visible** : Affichage des playlists programmées dans AzuraCast autour de l'émission.
