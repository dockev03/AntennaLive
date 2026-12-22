# OAD : Intégration OnAir-Desk

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **OAD-01** (Cx 3) **Connecteur AntennaLive dans OnAir-Desk** : Nouvelle source d'automation dans OnAir-Desk (interface AutomationConnector), au même titre que RadioDJ, AzuraCast et le simulateur.
- **OAD-02** (Cx 2) **Titre en cours / à venir en temps réel** : AntennaLive envoie à chaque changement le titre en cours et le suivant au format Track d'OnAir-Desk : titre, artiste, durée jusqu'au point de mix, heure de début, intro, outro.
- **OAD-03** (Cx 1) **Voyant ON AIR piloté par AntennaLive** : Quand la X32 signale le micro ouvert, AntennaLive appelle POST /api/onair d'OnAir-Desk avec son jeton : voyant et chronomètre micro sur l'écran studio.
  - 💬 PO : Prévoir aussi la possibilité d'appeler d'autres WebHook
- **OAD-04** (Cx 2) **Liaison sécurisée** : Jeton dédié généré dans OnAir-Desk, stocké chiffré côté AntennaLive (DPAPI), réseau interne uniquement, aucun port ouvert vers Internet.
- **OAD-05** (Cx 2) **Fonctionnement dégradé** : Si OnAir-Desk est injoignable, AntennaLive continue sans aucune incidence sur l'antenne et renvoie l'état complet à la reconnexion.

**Livré en 08a** (ADR-27) : OAD-04 et OAD-05. **Livré en 08b** (ADR-28) : OAD-01 à OAD-03 et webhooks génériques. Liaison essayée contre OnAir-Desk 0.12.0 en Docker le 17/12/2026 ; le voyant On Air demande la 0.12.1. Reste à vérifier au studio avec la recette 09.

## V1

- **OAD-06** (Cx 3) **Position de lecture exacte** : Pause, reprise, avance ou recul d'un titre répercutés sur l'écran studio : lève la limite connue avec RadioDJ (temps restant faux jusqu'au titre suivant).
  - **Livré en 16a** : recalage depuis la position du lecteur à l'envoi. Le serveur v2 fige les compteurs pendant la pause.
- **OAD-07** (Cx 2) **Signal direct / hors direct** : AntennaLive indique « live » à OnAir-Desk pour la bascule automatique entre le direct et le H24 AzuraCast.
  - **Livré en 16a** : la prise et le rendu publient ce signal. OnAir-Desk 0.13.0 le privilégie pendant 45 s.
- **OAD-08** (Cx 4) **Import du conducteur OnAir-Desk** : Le conducteur préparé dans OnAir-Desk (titres musicaux, éléments, heure de fin et éléments à couper) se charge dans AntennaLive en un clic.
  - **Livré en 16b** : copie locale du conducteur envoyé à l'écran studio. Les horaires de station restent dans OnAir-Desk. L'heure de fin apparaît dans AntennaLive comme objectif de déroulé. Un média sans correspondance unique reste marqué ABSENT et peut être relié à un fichier local.
- **OAD-09** (Cx 4) **Médiathèque AntennaLive comme bibliothèque OnAir-Desk** : OnAir-Desk cherche les titres (artiste, année, intro, étiquettes) dans la médiathèque AntennaLive au lieu de lire la base MariaDB de RadioDJ.
  - **Livré en 16c** : un poste AntennaLive désigné publie ses métadonnées sur OnAir-Desk 0.15.0. Le sélecteur cherche par titre, artiste, année et étiquettes dans la dernière copie reçue. La durée et l'intro renseignent la ligne du conducteur.
- **OAD-10** (Cx 2) **Heures réelles de passage** : Chaque élément réellement joué est horodaté et remonté à OnAir-Desk pour l'avance / retard et le bilan d'émission.
  - **Livré en 16b** : pointage des lignes audio importées, y compris jingles, pubs et chroniques enregistrées, à la première trame programme. L'envoi utilise les identifiants du conducteur et de la ligne. Les événements en attente survivent à la coupure de la liaison et au redémarrage.
- **OAD-11** (Cx 2) **Contrat d'API documenté** : Format d'échange versionné et décrit (OpenAPI / schémas partagés) pour faire évoluer les deux logiciels séparément.
  - **Livré en 16a** : contrat canonique recopié depuis OnAir-Desk 0.13.0 et négociation v1/v2 par la sonde.

- **OAD-12** (Cx 3) **Messages et ordres de la régie dans AntennaLive** : Les messages et ordres rapides envoyés depuis la page Régie d'OnAir-Desk s'affichent aussi sur le 24", avec retour « Vu ».
  - **Livré en 25d** : message et ordres affichés dans la colonne régie du 24", bouton **Vu** renvoyé à la page Régie (ADR-80, OnAir-Desk 0.17.0).
- **OAD-13** (Cx 2) **Liners OnAir-Desk** : Cartes de liners (nom, slogan, standard) affichables à la demande dans AntennaLive.
  - **Livré en 25d** : bouton **Liners…** de la colonne régie, cartes actives dans une fenêtre non bloquante.
- **OAD-14** (Cx 2) **Étiquettes et notes partagées** : Étiquettes (ex. FR) et notes de titre communes aux deux logiciels.
  - **Livré en 25e** : les étiquettes partaient déjà avec le catalogue ; les notes de titre s'y ajoutent sur demande (**Partager les notes de titre**, désactivé par défaut). AntennaLive est la seule source, OnAir-Desk les affiche en lecture seule (ADR-81, OnAir-Desk 0.18.0).
- **OAD-15** (Cx 2) **Simulateur AntennaLive pour les tests** : Mode qui rejoue un faux direct pour les tests de bout en bout d'OnAir-Desk.
  - **Livré en 25c** : outil console `tools/AntennaLiveSimulator`, au clavier ou en scénario, pour un OnAir-Desk de test (ADR-79).
