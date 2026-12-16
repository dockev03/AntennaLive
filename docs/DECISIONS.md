# Décisions (ADR courts)

Format : **ADR-n : titre** · statut · décision · raison. Ajouter en bas, ne pas réécrire l'historique.

- **ADR-1 : Plateforme** · acceptée · Windows 11 Pro x64, .NET 10 LTS, C#. · ASIO + X-USB sont Windows ; compétences équipe C#.
- **ADR-2 : UI** · acceptée · WPF + CommunityToolkit.Mvvm, léger, fidèle à la maquette. · Multi-écrans, tactile, rendu GPU, mature sur Windows. Alternative : Avalonia si portage Linux voulu un jour.
- **ADR-3 : Audio** · acceptée · NAudio, ASIO prioritaire (X-USB), WASAPI exclusif/partagé en secours. Mixage maison dans un thread dédié. · Source : cahier des charges.
- **ADR-4 : Base** · acceptée · SQLite embarquée mode WAL, Dapper, migrations SQL. MariaDB/PostgreSQL = V2 « Plus tard » (multi-postes). · Un seul poste, zéro serveur.
- **ADR-5 : Isolation audio** · proposée · MVP : thread audio haute priorité in-process (MMCSS « Pro Audio »). V1 : évaluer un processus audio séparé + IPC (named pipes) si l'UI peut le perturber. · AUD-04.
- **ADR-6 : Intégrations optionnelles** · acceptée · Chaque intégration derrière une interface, désactivable, simulateur fourni, jamais bloquante. · AZC-01, OAD-05.
- **ADR-7 : Secrets** · acceptée · Jetons chiffrés DPAPI (portée machine), réseau interne uniquement. · OAD-04, INS-05.
- **ADR-8 : Analyse audio** · acceptée · MED-07. Un worker unique décode hors du rendu et enregistre ses résultats dans SQLite après vérification de la révision du média. Le loudness intégré mono/stéréo suit l'annexe 1 de [l'UIT-R BS.1770-5](https://www.itu.int/rec/R-REC-BS.1770-5-202311-I/fr), avec pondération K à 48 kHz et double seuil sur des blocs de 400 ms. Le calcul interne évite de distribuer FFmpeg. Les silences de bord et les crêtes de forme d'onde sont mesurés dans la même passe. L'édition de marqueurs, la normalisation à la lecture et le BPM relèvent de MED-09, MED-10 et MED-20.

- **ADR-9 : Rendu de développement** · acceptée · AUD-04, AUD-07, AUD-06. Pour le MVP, mise en œuvre de l'ADR-5 dans le processus WPF via le thread de rendu MMCSS « Pro Audio » de NAudio. WASAPI partagé sur la sortie Windows par défaut, flux stéréo flottant à 48 kHz. La conversion en amont du tampon garde le décodage hors du callback et permet les essais sans X32. ASIO reste prioritaire au studio.

- **ADR-10 : Routage X-USB** · acceptée · AUD-01, AUD-02. NAudio.Asio 3.3.0 (MIT) accède au pilote Behringer installé via `AsioDevice.InitPlayback`. Un seul flux flottant à 48 kHz alimente 32 canaux. Chaque lecteur dispose d'une paire stéréo exclusive. Le moteur prend en compte toute la matrice en une fois entre deux blocs. WASAPI reste limité au conducteur A pour garder la pré-écoute hors programme et éviter un mixage implicite (AUD-10). Le repli automatique se fait à l'activation. Une perte en cours de lecture demande une reprise explicite.

- **ADR-11 : Préchargement et fondus** · acceptée · AUD-03, AUD-05. Chaque lecteur garde un suivant prêt à déclencher explicitement au prochain bloc. Le fondu enchaîné est calculé dans la paire de ce lecteur pour préserver la matrice X-USB et le secours WASAPI limité à A. Le titre entrant porte la durée et la courbe de la transition. Les réglages globaux sont persistés dans SQLite et copiés au chargement, avec remplacement possible par élément. Le décodage et la fermeture des fichiers restent hors du rendu.

- **ADR-12 : Médiathèque locale** · acceptée · MED-01, MED-02, MED-03. Les fichiers restent à leur emplacement. Le chemin absolu sans distinction de casse identifie un média. Un réimport actualise ses tags et sa durée en conservant son identifiant et son classement. [TagLibSharp 2.3.0](https://www.nuget.org/packages/TagLibSharp/2.3.0) (LGPL-2.1-only) lit les tags et les propriétés audio hors rendu. Pour l’AAC brut, compter les trames ADTS évite une estimation erronée à débit variable. [CommunityToolkit.Mvvm 8.4.0](https://www.nuget.org/packages/CommunityToolkit.Mvvm/8.4.0) (MIT) fournit les notifications de propriétés et la commande d’import annulable de WPF.

- **ADR-13 : Pré-écoute et décodage Vorbis** · acceptée · MED-06, MED-07. La pré-écoute utilise le lecteur Preview sur sa paire exclusive X-USB. Le secours WASAPI reste réservé au conducteur A. [NAudio.Vorbis 3.0.0](https://www.nuget.org/packages/NAudio.Vorbis/3.0.0) (MIT) raccorde [NVorbis 0.10.5](https://www.nuget.org/packages/NVorbis/0.10.5) (MIT, transitif) au lecteur NAudio. Ce décodeur géré permet la pré-écoute et l'analyse Ogg Vorbis sans codec Windows additionnel.

- **ADR-14 : Marqueurs de lecture** · acceptée · MED-05, MED-06. La saisie de temps en médiathèque fait partie du MVP. Cette décision précise l'ADR-8 : MED-08 porte l'éditeur avec forme d'onde et MED-09 la proposition automatique des cues. Les six repères sont facultatifs, en ticks depuis le début du fichier. Le cue out est exclusif. Le décodeur borne la lecture et prépare les positions avant le rendu. Le marqueur fade out donne le départ du fondu et reprend la courbe du lecteur. Le mode Auto de CON-05 utilisera le segue.

- **ADR-15 : Départs automatiques du conducteur** · acceptée · CON-05, CON-06, CON-04. Stop marque une fin de séquence en Assisté et un départ à la fin utile en Auto. Les enchaînements préparés se déclenchent à la trame dans le rendu, avec les paires A/B distinctes sur X-USB et une seule paire sur WASAPI. Les heures de passage utilisent la même règle de calcul que les départs automatiques. Une perte de sortie demande une reprise explicite.

- **ADR-16 : Édition du conducteur en direct** · acceptée · CON-07, CON-08, CON-09. Un départ validé par le rendu reste dans l'ordre de diffusion. L'édition annule les préparations devenues obsolètes et conserve la lecture en cours. Le conducteur pré-écoute la plage utile sur le même lecteur Preview que la médiathèque, avec une commande d'arrêt propre à la fenêtre qui a lancé l'écoute.

- **ADR-17 : Indicateurs et historique du conducteur** · acceptée · CON-10, CON-11, CON-12. Les deux seuils de fin de titre sont enregistrés dans les réglages locaux, avec orange à 10 s et rouge à 3 s par défaut. Le rouge est prioritaire. La fin prévue est la fin utile du dernier passage estimé. Une ligne rejoint l'historique au départ du titre suivant, à la fin de sa lecture ou à son arrêt. Le glisser-déposer depuis l'historique crée une nouvelle occurrence avec le même mode d'enchaînement.

- **ADR-18 : Grille et pages du cart wall** · acceptée · CW-01, CW-02, CW-03. Les pages et les affectations sont stockées dans `cart_page` et `cart_button`, une case étant repérée par (rangée, colonne) et non par un index : changer la taille de la grille ne déplace aucune affectation, et celles qui sortent de la grille sont conservées. Pendant l'étape 04a, toutes les cases jouent sur la voie `WallA` en one-shot, les voies B à D et la polyphonie relevant de CW-07 (V1). Un bouton est reconnu comme actif lorsque l'instantané du lecteur porte l'instance exacte de `PlaybackDisplay` qu'il a transmise, ce qui évite d'allumer deux cases portant le même titre. Le départ charge le fichier à l'appui (`LoadAsync`) : la latence réelle reste à mesurer au studio, et un pré-décodage des cases de la page affichée sera à décider avant 04b si elle est trop longue. L'affectation par sélection de case et bouton de la médiathèque est provisoire jusqu'au glisser-déposer (CW-06).

## Questions ouvertes
À poser au moment de l'étape concernée, pas avant.
1. Nom « AntennaLive » : vérifier INPI, domaine, GitHub.
2. Licence (INS-12) : propriétaire / open source ?
3. Format exact `Track` + interface `AutomationConnector` d'OnAir-Desk (à extraire de son code).
4. Messages OSC des touches User Assign X32 (à capturer).
5. MED-09 : « boucler le cue-in jusqu'à ce que l'animateur arrête de parler » : précision attendue (boucle d'intro tant que micro ouvert ?).
6. ~~« AntennaLive start » dans le tableur~~ : confirmé = **fader start**.
