# ENR : Émissions enregistrées au studio (PAD)

Enregistrer une émission entière hors antenne, comme en direct, puis la faire diffuser en H24 par AzuraPortail. S'appuie sur le mode répétition (CON-26, ADR-66) et sur la capture de la sortie programme (ANI-06). Contrat proposé : [studio-v1-enregistrements.md](../api/studio-v1-enregistrements.md). Colonnes : ID · Cx · Fonctionnalité. Ajouté le 28/12/2026.

- **ENR-01** (Cx 4) **Mode enregistrement** : dérouler l'émission hors antenne, sortie programme enregistrée en continu, 3 h par partie au plus. Refusé antenne prise. Rien au journal de diffusion ni au portail. Un arrêt brutal garde ce qui est écrit.
  - La répétition ne coupe pas le son de l'antenne : l'encodeur ne doit pas être connecté à AzuraCast. La fenêtre de départ le demande.
- **ENR-02** (Cx 3) **Parties** : bouton **Coupure pub** qui ferme la partie et ouvre la suivante, refaire la dernière partie, écouter, rogner le début et la fin. Aucun montage à l'intérieur.
- **ENR-03** (Cx 3) **Export** : un MP3 par partie et la liste des titres avec leurs horaires dans la partie. Utilisable sans le portail (dépôt manuel). Encodage sans nouveau paquet attendu, à vérifier.
- **ENR-04** (Cx 4) **Envoi au portail** : choisir un créneau « enregistré », envoyer les parties et les titres, file qui survit à une coupure et à un redémarrage, remplacement d'un envoi.
- **ENR-05** (Cx 2) **Suivi** : état de l'émission au portail (reçue, refusée avec motif, prête, diffusée, partielle, manquée), écran pub sans place signalé.

## Questions ouvertes
- **Source d'enregistrement** : entrée Windows choisie (retour du Main de la console) en attendant le X-USB ? En mixage interne, les micros ne passent pas par AntennaLive : sans console, l'enregistrement ne contient pas la voix.
