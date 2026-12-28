# INS : Installation / exploitation

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **INS-01** (Cx 1) **Base SQLite embarquée** : Aucun serveur de base de données à installer : un fichier, facile à sauvegarder.
- **INS-02** (Cx 1) **Journaux techniques** : Logs fichiers horodatés (Serilog), rotation automatique, pour diagnostiquer après coup.
- **INS-03** (Cx 1) **Base SQLite en mode WAL** : Journalisation WAL et sauvegarde à chaud : base robuste aux coupures, lecture et écriture simultanées.
- **INS-04** (Cx 3) **Tests automatisés** : Tests unitaires et tests du moteur audio sans carte son (sortie fichier), lancés à chaque version.
- **INS-05** (Cx 2) **Sécurité par défaut** : Aucun port ouvert vers Internet, secrets chiffrés (DPAPI), API locale protégée par jeton.

## V1

- **INS-06** (Cx 2) **Installeur Windows** : Installation en un clic (Inno Setup ou MSIX), assistant de première configuration (carte son, X32, dossiers).
- **INS-07** (Cx 2) **Sauvegarde / restauration** : Sauvegarde quotidienne de la base et de la charte, avec sept archives automatiques conservées. Dans **Outils**, sauvegarde à la demande et restauration avec confirmation et redémarrage.
- **INS-08** (Cx 3) **Démarrage et relance automatiques** : Case **Réglages → Maintenance → Démarrer avec Windows**, décochée par défaut. Après un plantage, le superviseur relance le studio et rouvre le conducteur à l'arrêt.
- **INS-09** (Cx 2) **Documentation utilisateur** : Guide animateur (1 page) + guide d'installation / administration.
- **INS-10** (Cx 2) **CI GitHub Actions et versions** : Compilation, tests et publication de l'installeur à chaque tag de version.
- **INS-11** (Cx 1) **Export des journaux pour le support** : Un bouton crée une archive des logs et de la configuration (sans secrets).

- **INS-13** (Cx 3) **Mises à jour** : Vérification de nouvelle version et mise à jour sans perdre base ni configuration.
- **INS-14** (Cx 2) **Supervision (endpoint santé)** : Point d'accès HTTP local exposant l'état (audio, X32, AzuraCast) pour Uptime Kuma, Grafana…
- **INS-16** (Cx 2) **Signature de l'exécutable** : Certificat de signature de code pour éviter les alertes Windows SmartScreen chez les autres radios.
- **INS-17** (Cx 2) **Version portable** : Lancement depuis un dossier ou une clé USB, sans installation.

## Hors périmètre et décisions ouvertes

- **INS-12** (Cx 1) **[À discuter]** **Choix de licence** : Open source (GPL / MIT), gratuit pour les associatives, ou commercial : à décider avant diffusion.
- **INS-15** (Cx 4) **[Plus tard]** **Option base MariaDB / PostgreSQL** : Uniquement pour le multi-postes : base partagée sur le réseau.
