# Prompt pour la session OnAir-Desk (étape 25c, OAD-15)

Facultatif : AntennaLive n'exige aucune modification d'OnAir-Desk. À coller dans une session ouverte sur le dépôt OnAir-Desk pour ajouter des tests de bout en bout.

```text
Contexte : AntennaLive fournit un simulateur console (.NET 10, dépôt AntennaLive,
tools/AntennaLiveSimulator) qui envoie un faux direct à OnAir-Desk par les routes des connecteurs
déjà en place (contrat docs/api/onair-desk.openapi.yaml). Le contrat ne change pas.
Objectif : des tests de bout en bout qui lancent ce simulateur contre une instance de TEST et
vérifient ce que voit l'écran studio. Travaille sur une branche dédiée, aucun nouveau paquet sans
accord, aucun secret dans le dépôt ni les journaux. Propose un plan avant de coder.

Lancement :
  ONAIRDESK_SIM_TOKEN=<jeton AntennaLive de test> \
  dotnet run --project <AntennaLive>/tools/AntennaLiveSimulator -- --url https://<hôte> --scenario direct --pas 5
- HTTPS obligatoire, adresse privée ou de bouclage, certificat racine approuvé par la machine qui
  lance le simulateur (/api/tls/root-ca.crt).
- Code de sortie : 0 tout accepté, 1 échec, 2 mauvais usage.
- Source d'automation de l'instance de test réglée sur AntennaLive.
- Scénario direct, une étape tous les `--pas` secondes : direct on ; jingle ; « Titre de test A »
  (Artiste Simulé, 180 s, intro 12 s, outro 8 s) ; micro on ; micro off ; pause ; reprise ;
  avance 30 s ; « Titre de test B » (Groupe Fictif, 200 s) ; arrêt ; direct off.
- Scénario conducteur : un conducteur doit être envoyé à l'écran studio avant le lancement. Chaque
  ligne audio passe dans l'ordre, avec sa référence et son heure réelle de passage.

Critères d'acceptation :
- direct : titre en cours et suivant affichés ; voyant On Air suivant le micro ; compteurs figés
  pendant la pause ; temps restant recalé après l'avance ; à la fin, plus de titre et hors direct.
- conducteur : une heure réelle enregistrée pour chaque ligne audio, bilan mis à jour.
- Le jeton n'apparaît ni dans les journaux ni dans les rapports de test.
- Documente la commande pour lancer ces tests, et dis-moi ce qui ne correspond pas au contrat.
```
