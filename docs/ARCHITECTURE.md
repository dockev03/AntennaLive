# Architecture

## Solution
```
AntennaLive.sln
src/
  AntennaLive.Core         Domaine pur : MediaItem, Cue points, Rundown (conducteur), règles d'enchaînement, heures fixes, IClock. Aucune dépendance.
  AntennaLive.Audio        Moteur : players, mixage, routage, fondus, pré-chargement, ASIO/WASAPI (NAudio). Thread audio dédié.
  AntennaLive.Data         SQLite (WAL) + Dapper, migrations SQL versionnées, repositories.
  AntennaLive.Library      Import, tags (TagLib#), analyse en tâche de fond (durée, silences, loudness R128, BPM), dossiers surveillés.
  AntennaLive.Integrations X32 (OSC), AzuraCast (REST), OnAir-Desk (client), AzuraPortail (client), webhooks. Chacun derrière une interface + simulateur.
  AntennaLive.Remote       Télécommande web (ANI-10) : serveur HTTPS Kestrel, appairage, certificat, page embarquée. Ne connaît du studio que `IRemoteStudio`.
  AntennaLive.App          WPF / MVVM : fenêtres multi-écrans, ViewModels, DI (Microsoft.Extensions.Hosting). `ScreenLayoutService` place les fenêtres (calcul pur dans `LayoutPlanner`, P/Invoke dans `Win32MonitorProvider`), sur le thread de l'interface uniquement.
  AntennaLive.Supervisor   Exécutable Windows : lancement et relance du studio selon le code de sortie. Aucun accès à l'audio, à la base ou au réseau.
tests/
  AntennaLive.Core.Tests, AntennaLive.Audio.Tests, AntennaLive.Integrations.Tests
tools/
  AntennaLiveSimulator (console) : faux direct envoyé à un OnAir-Desk de test (OAD-15)
  X32Simulator (console) : rejoue identité, faders, ON, abonnements, panne (X32-05)
  AzuraCastSimulator (console HTTPS, Kestrel du SDK) : Now Playing, auditeurs, DJ connecté, pannes (AZC-02, AZC-06), grille et réception du titre du direct par l'API ou par Icecast (AZC-05, AZC-04), médiathèque et téléchargement de fichiers WAV muets (AZC-03)
```
Dépendances : `App → (Audio, Library, Integrations, Remote, Data) → Core`. Jamais l'inverse. Pour le contrôle d'import, `Library` utilise le lecteur de fichiers d'`Audio` hors rendu.

## Flux d'exécution
```
UI thread (WPF) ──commandes──▶ EngineCommandQueue ──▶ Audio thread (ASIO callback)
     ▲                                                    │
     └──── snapshots d'état (positions, VU, fin dans) ◀───┘  ~30 Hz, lock-free
X32 OSC (UDP) ──événements fader/ON──▶ EngineCommandQueue (sans passer par l'UI)
```
- Le callback audio ne fait que : lire des buffers pré-décodés, mixer, appliquer gains/fondus. Décodage dans un thread de pré-chargement (AUD-03), buffers en anneau.
- Fader start → commande directe au moteur : latence cible < 20 ms.
- Les intégrations publient sur un bus d'événements interne (`IEventBus`) : `TrackStarted`, `TrackEnded`, `MicOn/Off`, `LiveChanged`… OnAir-Desk, AzuraCast, webhooks et as-run log s'y abonnent.
- Chaque intégration : `IHostedService` + reconnexion automatique + état affiché dans la barre d'état. X32 : désactivée, recherche, connectée, hors ligne, essais à rythme fixe (ADR-22).

## Lecteurs (abstraction unique)
`Player` = un élément courant, un suivant facultatif, une sortie routée et un état (`Empty, Loaded, Playing, Paused, Ending, Played`).
Utilisé par : lecteurs A/B du conducteur, chaque bouton du cart wall (via 4 voies A-D, CW-07), chaque cartouche (CAR-01..03), pré-écoute (PFL).

### Sorties et matrice (01b, AUD-01, AUD-02)

Lancer `dotnet run --project src/AntennaLive.App`. La fenêtre s'ouvre sans solliciter la carte. Vérifier les paires avant de choisir **Activer X-USB (secours : mixage interne)**. Le pilote ASIO dont le nom contient « X-USB » doit fournir 32 sorties à 48 kHz. NAudio utilise la taille de bloc préférée du pilote. Le voyant indique la sortie active. Les numéros désignent les retours USB vers la console, indépendamment de leur affectation aux tranches X32.

| Lecteurs | Paires USB par défaut |
|---|---|
| Conducteur A et B | 1/2 et 3/4 |
| Cart wall A à D | 5/6 à 11/12 |
| Cartouches 1 à 8 | 13/14 à 27/28 |
| Libre | 29/30 |
| Pré-écoute (PFL) | 31/32 |

Choisir un lecteur puis **Ouvrir…** et **Lecture**. En ASIO, changer de lecteur laisse les autres jouer. Les noms des lecteurs en lecture apparaissent en turquoise. Pour permuter deux paires, modifier les deux lignes avant **Enregistrer et appliquer**. La matrice refuse les doublons. Elle est enregistrée dans `setting` sous `audio.xusb.leftChannels.v1` (canaux gauches impairs, ordre de `PlayerId`). Un échec d'écriture conserve le routage actif. Au démarrage, un réglage invalide bloque ASIO jusqu'à correction et laisse le mixage interne disponible.

`StudioPlayers.Read` prend une seule référence à la matrice immuable au début du bloc. Il efface les 32 canaux, lit les 15 lecteurs sur un tampon stéréo réutilisable et copie gauche et droite dans les canaux entrelacés. Une paire libre reste silencieuse. Les changements s'appliquent au bloc suivant, sans accès à SQLite, verrou ni allocation dans le rendu.

**Mixage interne (ADR-29).** Si l'ouverture ASIO échoue ou si l'on choisit **Mixage interne (sans console)**, tous les lecteurs sont additionnés sur la carte du programme (Windows par défaut ou carte choisie), sauf la pré-écoute. La somme est bornée à la pleine échelle et **SAT** signale un dépassement. Le badge **MODE DÉGRADÉ** n'apparaît que si X-USB était demandée. Après un arrêt signalé par le pilote ou une demande de réinitialisation ASIO, la fenêtre signale la perte de sortie et met les lecteurs en pause. Réactiver la sortie puis reprendre la lecture explicitement. Pour repasser du mixage interne à ASIO, choisir **Couper la sortie et mettre en pause** puis réactiver X-USB.

**Casque en mixage interne (ADR-30).** `HeadphoneOutput` ouvre une seconde sortie WASAPI qui lit directement le lecteur de pré-écoute. Le rendu du programme ne lit ni les échantillons ni les commandes de ce lecteur : chaque lecteur n'a qu'un consommateur. `HeadphoneOutput` ferme toujours une carte avant d'ouvrir la suivante, hors des threads de rendu et de l'interface. Une surveillance, une fois par seconde, détecte une perte non signalée et le retour d'une carte. `WindowsAudioDevices` liste et ouvre les cartes ; les tests utilisent des cartes simulées.

**Enregistreur rapide (ADR-92).** `QuickRecorder` (Audio) capte une entrée Windows indépendamment de la sortie : le thread de capture remplit un tampon préalloué, un thread d'écriture produit le WAV. `RecorderViewModel` (App) range ensuite le fichier en médiathèque et le charge dans la première cartouche vide.

**Tampon antenne (ADR-93).** `AirBuffer` (Audio) partage `CaptureRing` avec l'enregistreur rapide et écrit un WAV par minute dans `airbuffer`, purge comprise, sur un seul thread dédié qui reprend seul après une panne. `AirBufferViewModel` (App) porte le réglage `airbuffer.v1` et le voyant.

**Réécoute antenne (ADR-94).** `IAirSource` (Audio) rend l'étendue disponible et ouvre un passage (crêtes, trous, export WAV) ; `LocalAirSource` lit `airbuffer`, le portail viendra en seconde source. `AirReplayViewModel` (App) porte la sélection, la pré-écoute et l'envoi en cartouche.

**Retour H24 (ADR-48).** `H24Stream` décode le flux public sur son propre thread, une instance par connexion, dans un `PcmBuffer` de 3 s. `H24ReturnService` publie une `H24Route` immuable (connexion, paire, PFL) que le moteur lit une fois par bloc. En X-USB, `StudioPlayers` ajoute le retour à sa paire si aucun lecteur ne l'occupe, et à la paire de pré-écoute si aucun extrait n'y est chargé. En mixage interne, la source du casque lit le lecteur de pré-écoute puis le retour ; le programme ne le lit jamais. Le service tourne sur une horloge de 250 ms et sur les changements de la console et des réglages, hors des threads UI et audio.

**Recette du casque, hors antenne.** Choisir deux cartes physiques distinctes, lire un titre et une PFL, et vérifier que la PFL sort seulement au casque. Débrancher le casque, puis la carte de secours : le programme ne doit pas s'interrompre. Rebrancher : la PFL redevient disponible sans repartir.

**Recette hors antenne sur X32.** Configurer la carte en 32 sorties à 48 kHz, isoler la pré-écoute du programme et vérifier les retours sur la console. Lire deux contenus distincts en parallèle, vérifier gauche/droite, 31/32 et le silence de la paire libre. Permuter deux paires, vérifier la persistance après redémarrage, puis mesurer la latence et contrôler les décrochages en manipulant la fenêtre. Tester une perte du pilote et la réactivation en secours.

### Limiteur et latence (23a, AUD-13, AUD-15)

- `OutputLimiter` traite la sortie sur place à la fin du rendu : `StudioPlayers.Read` pour les 32 canaux X-USB (16 paires), `StereoMix` pour le programme du mixage interne, après la mesure SAT et avant la borne à la pleine échelle et la détection de blanc. La pré-écoute et le casque n'y passent pas.
- Chaque paire a son état (retard de 48 trames, file du minimum glissant, moyenne glissante, gain), réservé au constructeur. `Configure` publie une référence immuable lue une fois par bloc ; `Reset` vide l'état dans `PauseAll`, quand plus aucun rendu ne tourne.
- Tant que l'application n'a rien configuré, la sortie passe sans retard (tests du moteur). L'application charge `audio.limiter.v1` avant toute activation.
- `LimiterReduction` garde la plus forte réduction jusqu'au relevé de l'interface, comme `LevelMeter`.
- `StudioOutput.ProgramLatency` et `HeadphoneLatency` rendent `OutputLatency` : latence du pilote (`AsioDevice.OutputLatencySamples`, `IWaveLatency.AverageLatency` de WASAPI) lue hors du rendu, plus `StudioPlayers.LimiterDelay`.

**Recette hors antenne.** Mixage interne : lancer deux sons forts ensemble, vérifier SAT et LIM allumés et l'absence de distorsion audible ; couper le limiteur et réactiver pendant la lecture, sans clic. Sur X32 : envoyer un titre au-dessus de -1 dBFS sur une voie et lire son vumètre de tranche, puis comparer la latence affichée avec le réglage de tampon du pilote X-USB.

### Détection de blanc et secours (14a, AUD-09)

Le mixage interne mesure le programme stéréo après le limiteur et l'écrêtage. Pour la X32, le pilote ASIO travaille en duplex sur la paire d'entrée sélectionnée et conserve les 32 sorties. Les échantillons de l'entrée servent à la mesure et ne sont pas injectés dans les sorties. Le tampon de conversion multicanal est alloué avant l'ouverture du flux. Si le pilote refuse l'entrée, AntennaLive rouvre la sortie seule. Les deux modes publient les mesures sans lock ni allocation. Le thread de l'interface lit l'état pour afficher le voyant et appeler le service de secours. La préparation du fichier reste asynchrone et le rendu continue pendant l'alerte.

**Recette hors antenne.** Sur X32, renvoyer le Main L/R vers l'ordinateur sur la paire USB choisie et vérifier que le retour du lecteur A est ouvert vers le Main L/R. Préparer un titre valide dans la catégorie **Secours**. Activer la surveillance dans les réglages, appliquer et activer X-USB. Jouer du son sur le programme jusqu'à voir **SURVEILLANCE ACTIVE**. Couper les sources, laisser la tranche du lecteur A ouverte et vérifier le départ du secours et l'alerte après la durée réglée. Pendant un second essai, envoyer du son au micro ou depuis une source externe avant l'échéance et vérifier que le délai repart de zéro. Vérifier la PFL isolée, la reprise manuelle avec **Arrêter le secours**, et la mesure indisponible après la perte du pilote. Refaire en sélectionnant explicitement le mixage interne. Une paire USB mal routée peut transporter un silence numérique avec des trames valides. Vérifier le signal du bus avant de laisser la surveillance en service.

### Lecture et décodage (01a, AUD-04, AUD-07, AUD-06)

- `WasapiOutput` demande à NAudio un thread de rendu dédié, piloté par événements, avec MMCSS « Pro Audio ». Les 20 ms demandées au pilote ne garantissent pas la latence réelle.
- `LevelMeter` garde la crête de chaque lecteur, et du programme en mixage interne, jusqu'au relevé de l'interface. Le rendu l'alimente sans verrou ni allocation. `MeterBallistics` calcule l'affichage avec l'horloge injectée.
- `DecodedTrack` ouvre le fichier sur un autre thread (WAV PCM ou flottant, autres formats selon les codecs Media Foundation de Windows). Il convertit en flottants stéréo à 48 kHz, avec rééchantillonnage WDL si nécessaire et duplication du mono. Chaque titre dispose d'un tampon circulaire de 500 ms au maximum.
- Les producteurs de commandes se synchronisent entre eux. La file accepte 64 commandes. En cas de saturation, les méthodes `Try*` renvoient `false` et un changement de titre échoue sans remplacer le précédent.
- À chaque bloc, `Player.Read` traite les commandes présentes au début du bloc, copie les échantillons disponibles et complète par du silence. Aucun accès au fichier, verrou, appel UI, log ou allocation dans ce chemin. Une sous-alimentation incrémente `Underruns` sans avancer la position pour les trames manquantes.
- `Ending` indique que le décodeur a atteint la fin et qu'il reste des trames en mémoire. `Played` marque la dernière trame remise à la sortie. **Pause** conserve la position, **Arrêt** revient au début. La relecture réarme le décodeur hors du rendu. La fenêtre lit un instantané cohérent à environ 30 Hz, sans piloter le rythme audio.

Pour tester sans périphérique, exécuter `dotnet test tests/AntennaLive.Audio.Tests`. Les tests génèrent leurs WAV et remplacent la sortie matérielle par une simulation. Pour un essai à l'écoute, vérifier la hauteur, la durée et les canaux avec des fichiers mono et stéréo à 44,1 et 48 kHz, puis déplacer la fenêtre pendant la lecture et vérifier la reprise après une pause.

### Préchargement et fondus (01c, AUD-03, AUD-05)

1. Choisir le lecteur. Saisir les durées en millisecondes et choisir la courbe. **Définir par défaut** enregistre les valeurs pour les prochains fichiers de tous les lecteurs dans `setting` sous `audio.fades.v1`. À la première utilisation, les trois durées valent zéro.
2. Pour personnaliser un élément, ajuster les valeurs juste avant **Ouvrir…** ou **Précharger…**. Après réussite, les champs reprennent les valeurs globales. **Valeurs globales** annule la saisie. Modifier ces champs ne change aucun titre déjà chargé.
3. **Précharger…** prépare ou remplace le suivant, sans interrompre le courant. Attendre **Prêt** puis choisir **Lancer le suivant**. Le déclenchement reste manuel, même à la fin du courant. **Ouvrir…** remplace le courant et efface le suivant.

`Player.PreloadAsync` attend le remplissage initial ou la fin d'un fichier court. Un échec ou une annulation conserve le suivant précédent. `TryStartNext` place le titre prêt dans la file sans repasser par l'UI ni rouvrir le fichier. Si la file est pleine, le titre reste disponible. La première trame arrive au prochain bloc traité. La latence physique dépend du pilote.

Commandes moteur du cart wall (04b), toutes sans allocation ni verrou dans le callback. `Player.PlayReplacingAsync` ouvre le fichier hors callback puis met en file `ReplaceWithFade` : la nouvelle piste démarre à gain 1 (`Transition.Start` avec `hardStart`) pendant que l'ancienne descend sur N trames, durée 0 = coupe sèche. `TryFadeStop` met en file `FadeStop` : rampe de gain jusqu'à `RenderLimit` (mécanisme `SetRelease` du conducteur), puis l'état passe à `Played` ; une seconde commande pendant la rampe est ignorée. Une piste en boucle (`loop`) est rebouclée par le thread de décodage dans le même anneau de 0,5 s, le callback ne voit jamais de fin ; sa longueur est `long.MaxValue` et elle est ouverte sans fondu propre.

Le moteur calcule les gains sur les trames consommées à 48 kHz. L'entrée part de zéro et la sortie atteint zéro à la fin naturelle. Si elles se recouvrent, le gain le plus faible prévaut. La durée estimée du fichier est remplacée par le nombre réel de trames dès que le décodeur a atteint la fin. Une rampe d'une seule trame prend son gain final.

Pendant la lecture, la durée **Enchaîné** du titre entrant détermine le chevauchement, limité au temps restant du sortant et à la durée de l'entrant. La transition remplace l'entrée simple et part du niveau courant du sortant. À zéro ou sans lecture active, seule l'entrée simple s'applique. La position affichée suit l'entrant. Une pause fige les deux titres. Un arrêt abandonne le sortant et réarme l'entrant. Un nouveau départ pendant un fondu abandonne la source la plus ancienne.

Les deux signaux restent sur la paire du lecteur. En linéaire, les gains suivent `1 - t` et `t`. À puissance constante, ils suivent `cos(πt/2)` et `sin(πt/2)`. Garder de la marge pour les sources corrélées, dont la somme peut dépasser le plein niveau. Le décodeur ferme le fichier sortant hors du rendu.

**Recette hors antenne.** Précharger deux signaux distincts à tour de rôle, essayer une coupe puis un enchaînement de 2 000 ms sur chaque courbe. Vérifier la pause, la reprise, la fin naturelle et la persistance des valeurs globales. Sur X32, contrôler l'absence de fuite vers les autres paires et mesurer le délai entre la commande et la sortie. En mixage interne, vérifier l'enchaînement de A vers B à l'oreille.

### Médiathèque (02a, MED-01, MED-02, MED-03)

Le bouton **Médiathèque** ouvre une fenêtre indépendante, même sans sortie audio active. Sélectionner la catégorie cible, puis déposer des fichiers ou des dossiers depuis l’Explorateur. Les boutons **Fichiers…** et **Dossiers…** acceptent aussi une sélection multiple. Les fichiers restent à leur emplacement. En l’absence de titre, le nom sans extension sert de titre.

La liste propose huit catégories initiales. **Ajouter** crée une catégorie principale et **+ Sous-catégorie** crée un enfant de la catégorie sélectionnée. Chaque niveau a sa propre couleur. **Classer la sélection** affecte les lignes sélectionnées à la cible, y compris **Sans catégorie**. Supprimer une catégorie sans enfant conserve ses titres sans classement. Supprimer d’abord les sous-catégories pour retirer leur parent.

`MediaImporter` parcourt les dossiers hors UI et ignore les répertoires de jonction et les liens de répertoire pour éviter les cycles. Il lit les MP3, WAV, FLAC, AAC brut, M4A et OGG. Les extensions non retenues sont comptées comme ignorées, les fichiers illisibles comme erreurs. Le traitement continue avec les autres fichiers. Depuis 15c, l'import vérifie aussi la lecture effective avec le décodeur du studio.

La migration 002 ajoute `media`. La clé unique `path_key` contient le chemin absolu en majuscules invariantes. Le réimport du même chemin conserve le classement même si la cible a changé. La durée est enregistrée en ticks de `TimeSpan` (100 ns). Les transactions de 64 titres au maximum excluent toute lecture de fichier. L’annulation conserve les lots validés. Ni le moteur ni le callback audio ne sont sollicités.

**Étiquettes et décennies (15a, MED-16, MED-17).** La fenêtre permet de modifier les étiquettes d'un titre, une par ligne. La recherche les inclut et les filtres par étiquette et par décennie se combinent avec le texte saisi. Le réimport conserve les associations. La décennie est calculée à partir de l'année du média, arrondie à la dizaine inférieure. Les médias sans année restent visibles avec le filtre Toutes les décennies.

**Statistiques (26a, STA-01, STA-02).** `AsRunRepository.ReadStatisticsAsync` joint le journal à la médiathèque (catégorie racine, étiquette FR, conducteur) ; `PlayStatistics` (Core, pur) classe titres et artistes et calcule la part francophone ; onglet Statistiques de la fenêtre du journal (ADR-82).

**Dossiers surveillés, validité et dépôt Windows (15b, MED-11, MED-13, MED-18).** `WatchedFolderService` lit `library.watchedFolders.v1` et parcourt les dossiers configurés en tâche de fond. Les notifications de `FileSystemWatcher` déclenchent un relevé et un relevé de secours a lieu toutes les 30 s. Un fichier est importé après deux relevés stables et une ouverture qui exclut les écritures. Les jonctions sont ignorées et l'entrée déjà connue est conservée. L'Explorateur réutilise le même import par chemin pour insérer le lot au point de dépôt dans le conducteur ou affecter un fichier à une cartouche disponible.

La migration 017 ajoute `valid_from` et `valid_to`, en numéros de jours `DateOnly`. L'application traduit les dates locales inclusives en échéances monotones et publie un instantané lu par le moteur au départ. Le callback vérifie les départs préparés, y compris les heures dures, avant de toucher à la lecture sortante. Il ne consulte ni la base ni l'interface. Le conducteur Auto saute les titres hors période. La validité suit l'identifiant du média et les réimports la conservent.

**Fichiers manquants et contrôle d'import (15c, MED-12, MED-19).** La médiathèque vérifie les chemins à son ouverture et sur demande, en tâche de fond. Elle distingue un fichier manquant d'un emplacement inaccessible. La réassociation vérifie le remplacement avant une écriture transactionnelle sur le même identifiant. Elle refuse un chemin déjà attribué ou une durée incompatible avec les repères. L'analyse de l'ancien fichier est invalidée. Le conducteur, le cart wall et les cartouches utilisent le nouveau chemin pour les prochains chargements. Une lecture en cours continue sur le fichier déjà ouvert.

`MediaImporter` contrôle les nouveaux fichiers et les réimports avec les lecteurs studio. Le contrôle parcourt le son jusqu'à la fin et vérifie aussi les longueurs déclarées quand le format le permet. Les fichiers corrompus, tronqués, vides ou incompatibles sont refusés avant le lot SQLite. Le rapport indique les compteurs, le chemin et le motif des refus et des avertissements. Le dernier rapport reste consultable en mémoire, y compris après une annulation pour les lots déjà enregistrés. La qualité faible déclenche un avertissement, sans limiter les imports. Voir ADR-44 pour les seuils.

**Recette 15c hors antenne.** Importer un lot avec un WAV valide, un autre tronqué et un titre à faible débit. Ouvrir le dernier rapport d'import et contrôler les motifs. Affecter le titre valide au conducteur, au cart wall et à une cartouche, déplacer le fichier, puis lancer **Vérifier les fichiers**. Avec le filtre **Fichiers manquants**, réassocier le titre, vérifier qu'il sort du filtre et lancer chaque affectation depuis son module.

**Recette 15b hors antenne.** Choisir une catégorie et surveiller un dossier pendant une lecture. Y copier un WAV, vérifier son import, redémarrer puis vérifier que le WAV n'est présent qu'une fois. Déposer deux fichiers de l'Explorateur entre deux lignes du conducteur puis un fichier sur une cartouche. Régler la fin de validité sur la veille. Vérifier le refus en Manuel et au fader X32, puis le saut en Auto et la disponibilité de la pré-écoute.

**Recette hors antenne.** Lancer une lecture, déposer un dossier contenant plusieurs formats et un fichier illisible, puis annuler et relancer l’import. Contrôler la progression du lecteur, les compteurs d’import et les durées. Classer plusieurs titres, modifier la couleur et rouvrir la médiathèque. Vérifier la persistance et l’absence de doublon après un nouveau dépôt du même dossier.

### Recherche, pré-écoute et analyse (02b, MED-04, MED-06, MED-07)

La recherche combine tous les mots saisis. Chaque mot peut correspondre au titre, à l'artiste, au chemin de catégorie ou au début de l'année. La recherche ignore les accents et la casse. Dans la fenêtre principale, choisir un lecteur du conducteur, du cart wall ou du cartoucheur, puis déposer le résultat sur **Précharger**. Le lecteur garde le titre qu'il diffuse jusqu'au déclenchement explicite du suivant.

La PFL lit jusqu'à dix secondes du média sélectionné, sur la paire Preview avec X-USB (31/32 par défaut) ou sur la carte du casque en mixage interne. **Arrêter la PFL** ou fermer la médiathèque libère le fichier.

La migration 003 met les médias existants en attente d'analyse. Un réimport incrémente leur révision. Le worker traite un fichier à la fois et enregistre la durée décodée, le niveau LUFS intégré, les silences de bord à −50 dBFS et une crête absolue de 0 à 255 toutes les 100 ms. Le dernier octet couvre la fenêtre partielle. Pour un média entièrement silencieux, les deux silences de bord valent sa durée. Les fichiers de moins de 400 ms ou sous le seuil absolu ont un loudness vide. Le réimport relance aussi les analyses en échec. La base, la recherche et le décodage restent hors du callback.

**Recette hors antenne.** Pendant la diffusion sur A, chercher un titre par artiste et année, le précharger sur B et écouter ses deux extraits. Sur la X32, vérifier que les deux extraits sortent uniquement sur la paire Preview et que la piste A continue. Basculer en mixage interne sans carte de casque et vérifier que la commande PFL signale la sortie indisponible.

### Marqueurs de lecture (02c, MED-05)

Sélectionner un titre et ouvrir **Marqueurs…**. Saisir un temps depuis le début du fichier, par exemple `00:01:23.450`. Un champ vide efface le repère. Par défaut, la fenêtre utile va du début à la fin du fichier. Le cue in doit précéder le cue out, et les quatre autres positions se placent dans cette fenêtre. Elles peuvent coïncider entre elles.

Au préchargement depuis la médiathèque, la lecture démarre au cue in et s'arrête avant la trame du cue out. **Arrêt** réarme au cue in. Le fondu de sortie démarre au repère fade out et atteint zéro sur la dernière trame utile, avec la courbe du lecteur. Sans repère fade out, la durée de sortie configurée s'applique. Le segue et le début d'outro sont conservés avec le média.

**PFL · Début** part du cue in. **PFL · Fin d'intro** part de la fin d'intro et s'active lorsque le repère est renseigné. **PFL · Fin** part au plus dix secondes avant le cue out et jamais avant le cue in. Les trois extraits s'arrêtent au plus tard au cue out. La PFL emprunte la paire Preview X-USB, ou la carte du casque en mixage interne.

La migration 004 ajoute six colonnes facultatives en ticks `TimeSpan`. Un réimport conserve les positions toujours valides pour la nouvelle durée. Le décodeur limite sa fenêtre selon la durée fournie par le fichier ouvert. Le rendu ne manipule que les trames consommées et le gain.

**Recette hors antenne.** Pendant la diffusion sur A, renseigner les six temps, puis écouter Début, Fin d'intro et Fin en vérifiant la paire Preview sur la X32. Précharger le média sur B et contrôler ses bornes et son fondu de sortie. Rouvrir la médiathèque et vérifier les valeurs enregistrées.

### Normalisation, cues proposés et boucle d'intro (12a, MED-10, MED-09)

L'analyse enregistre aussi la crête absolue du fichier (`peak_dbfs`) et mesure les silences de bord au seuil réglé (`LoudnessSettings`, clé `audio.loudness.v1`). `MediaItem` porte les mesures (`Loudness`), les cues proposés (`AutoCues`) et l'option `IntroLoop` ; `PlayMarkers` complète les marqueurs saisis par les cues proposés et sert au conducteur, aux lecteurs A/B et à la pré-écoute. Les dernières mesures restent lues pendant une nouvelle analyse. Un changement de seuil incrémente la révision de tous les médias : une analyse en cours au seuil précédent ne peut plus s'enregistrer.

Chaque `Player` convertit les mesures en gain linéaire à l'ouverture du fichier. `DecodedTrack` multiplie les échantillons dans son thread de décodage, avant le tampon circulaire : le rendu ne change pas. La boucle d'intro suit `IntroHold` (un par lecteur : micro ouvert, relayé par `MicIntroLoop` depuis le thread réseau, et demande manuelle). Le décodeur s'arrête d'écrire à la fin d'intro et décide quand il reste au plus 100 ms à lire : retour au cue in, ou suite du titre. Les trames ajoutées décalent `Length`, `Duration`, `IntroLength`, `SegueOffset` et le repère de fondu, lus sans verrou par le rendu et l'interface. Une intro de moins d'une seconde ne boucle pas. Un retour au début (Arrêt) remet les tours à zéro.

### Traitement par catégorie et atténuation par jingle (23b, AUD-14, CW-13)

`TrackProcessor` (Audio) applique coupe-bas, présence et compresseur dans le thread de décodage de `DecodedTrack`, juste après le gain de normalisation : le rendu lit des échantillons déjà traités. Chaque `Player` demande les paramètres à l'ouverture du fichier à son `ITrackProcessingSource` (implémenté par `ProcessingPreferences`, qui lit le profil de la catégorie du média et de ses parentes) ; une erreur donne un titre sans traitement. L'atténuation vit dans `StudioPlayers.Render` : par bloc, une case du cart wall marquée `Ducks` en lecture fait tendre le gain des lecteurs A/B et des cartouches vers le plancher réglé (`DuckSettings`), en rampe linéaire, sans allocation ni verrou (ADR-69).

### Varispeed (23e, AUD-16)

`Player.Speed` (de 0,92 à 1,08, réglable depuis n'importe quel thread) est lue par le rendu à chaque bloc. À 1 depuis le chargement, `Player.Render` garde son chemin direct. Sinon `Varispeed` (Audio, thread du rendu seulement) prend le relais : petit tampon de 256 trames lu dans le `PcmBuffer`, fondus (`Transition.Apply`) appliqués à ces trames, puis interpolation Catmull-Rom vers la sortie. La lecture d'avance se limite au besoin du bloc ; un fondu de sortie posé ensuite est appliqué aux trames déjà lues (`Varispeed.ApplyRelease`). La position publiée reste en trames du titre ; `RundownPlayback` convertit la distance au point de mix en trames de sortie (`Player.OutputFrames`). Chaque nouveau titre remet la vitesse à 1 (ADR-71).

### Éditeur de marqueurs et forme d'onde (12b, MED-08)

`WaveformPeaks` et `WaveformViewport` (Core) portent les crêtes et la fenêtre visible, sans WPF : conversions temps et pixel, zoom centré sur le pointeur (borné à 1 ms par pixel), défilement, aimantation. `WaveformReader` (Audio) calcule à la demande les crêtes fines d'un fichier (une case d'une milliseconde, minimum et maximum, même durée que l'analyse) ; `MediaRepository.WaveformAsync` relit à la demande la forme d'onde enregistrée à l'analyse (un octet par 100 ms), jamais dans la liste des médias. `WaveformControl` (App) dessine, avec une géométrie remise en cache tant que la fenêtre ne change pas, et gère souris, tactile (un doigt, pincement à deux) et clavier.

`MarkersDialog` calcule les crêtes fines en tâche de fond à l'ouverture, hors du thread audio, et reste utilisable sans elles (fichier illisible : message, champs actifs). La pré-écoute libre passe par `StudioPreview.PlayFromAsync` : le lecteur de pré-écoute (ADR-29, ADR-30) lit depuis le curseur jusqu'à la fin du fichier avec le gain de loudness ; la tête de lecture vient de `StudioOutput.PreviewSnapshot` et n'est affichée que tant que cette fenêtre est la propriétaire de la pré-écoute.

Sur les lecteurs A/B, `DeckWaveform` lit une fois par titre (identifiant du média de l'instantané) les marqueurs et la forme d'onde enregistrée, puis ne déplace que la tête de lecture (cue in + position lue ; bornée dans l'intro pendant la boucle d'intro). Aucun accès au moteur audio, aucune écriture.

### Lecteurs du conducteur (03a, CON-01 à CON-03)

Déposer un titre de la médiathèque sur **Précharger** dans le bloc A ou B. On peut aussi choisir le lecteur dans le sélecteur commun, qui propose l'autre lecteur après un lancement. Chaque bloc commande sa propre paire. En mixage interne, les deux blocs sont disponibles et sortent ensemble.

En cas de recouvrement, le bandeau suit le dernier lecteur du conducteur à avoir commencé à fournir des échantillons. Si le titre se termine et que l'autre lecteur continue, le bandeau revient à ce dernier. La position et les métadonnées proviennent du même instantané. Le temps écoulé part du cue in et le restant s'arrête au cue out ou à la fin du fichier. Le compteur d'intro utilise le repère MED-05, exprimé depuis le début du fichier. Il se fige en pause et disparaît lorsque la position atteint le repère ou si le repère est absent.

### Enchaînements du conducteur (03b, CON-05, CON-06, CON-04)

Le conducteur vit en mémoire et prépare jusqu'à deux lignes à venir. L'application publie les départs préparés. Le rendu découpe le bloc à la trame du départ, sans décoder, allouer ni appeler WPF. Sur X-USB, chaque lecteur conserve sa paire, y compris pendant le chevauchement. En mixage interne, A et B alternent de la même façon et leur somme sort sur la carte Windows.

Le mode Manuel attend une commande à chaque titre. Le mode Assisté attend une commande initiale et s'arrête après une ligne Stop. Le mode Auto démarre à son activation si la sortie est disponible et reprend après le Stop à la fin utile du titre. Auto et Coupe sèche prennent le segue relatif au cue in, avec la fin utile comme repli. Auto laisse finir le sortant. Coupe sèche le coupe au départ de l'entrant. Fondu programme le départ avant la fin utile, avec un recouvrement borné par les deux durées et la durée Enchaîné configurée. La courbe configurée s'applique aux deux lecteurs. Un départ explicite au clic utilise l'enchaînement immédiatement.

Les estimations sont actualisées chaque seconde à partir de l'horloge locale, de la position rendue et des mêmes offsets de transition. Elles restent indicatives au-delà d'une attente manuelle. Si le suivant est indisponible, le titre en cours finit. Une ligne en échec demande un nouveau départ explicite. Une perte de sortie désarme les départs préparés. La reprise reste explicite après réactivation de la sortie.

### Conducteur enregistré et lignes spéciales (11a, CON-16, CON-13)

`RundownSequence` (Core) décide de l'ordre de passage : prochain titre, lignes qui retiennent la suite, heures estimées. Les lignes spéciales ne vont jamais au moteur audio ; elles sont marquées passées au départ du titre qui les suit. Le titre en cours reste la ligne juste avant `rundownNext`.

`RundownAutosave` écrit la liste entière dans une transaction, 500 ms après la première modification, hors du thread de l'interface. Les écritures se suivent dans l'ordre ; un échec s'affiche et est réessayé après 5 s. À la fermeture, les écritures en attente ont 3 s pour finir. `RundownStore` relit les lignes avec leurs médias et retient le dernier conducteur ouvert (réglage `rundown.last.v1`).

### Heures fixes (11b, CON-14, CON-15)

`RundownFixedTimes` (Core) situe chaque heure dans le temps réel et écarte celles qui étaient passées au premier départ. `RundownSequence.Schedule` s'en sert pour les heures estimées, les lignes qui seront sautées et l'écart avec la prochaine heure. Une fois une heure souple passée, la ligne calée prend la place du prochain titre (`NextTrackIndex`) et suit l'enchaînement normal.

Pour une heure dure, la fenêtre décode l'élément une minute avant et publie une échéance (`SetFixedLaunch`). Le rendu découpe le bloc à la trame voulue, éteint les deux lecteurs du conducteur en 300 ms et lance l'élément. Un départ préparé avant la coupe est ensuite refusé tant que l'interface n'a pas publié la suite : un titre sauté ne revient pas à l'antenne. L'état envoyé à OnAir-Desk annonce l'élément calé comme titre suivant et raccourcit la durée du titre qu'il coupera ; le contrat ne change pas.

### Liaison X32 (06a, X32-05, X32-01, X32-03)

`X32Service` lit les réglages au démarrage et fait vivre `X32Client` en tâche de fond. Un changement enregistré relance la liaison sans redémarrer l'application. `X32LinkState` porte les règles de délai, sans réseau ni horloge. `X32StatusViewModel` alimente le voyant de toutes les fenêtres. Le moteur audio ne connaît pas la X32 : console absente, muette ou débranchée, la lecture se commande à l'écran.

**Recette hors antenne.** Lancer le simulateur, activer la X32 avec l'adresse `127.0.0.1` et vérifier **CONNECTÉE**. Saisir `panne` pendant une lecture : le voyant passe à **HORS LIGNE** en 6 à 8 s et le son continue. Saisir `reprise` : retour à **CONNECTÉE** en 2 s environ. Au studio, vider l'adresse et vérifier que la vraie console est trouvée. Si elle ne l'est pas, contrôler le pare-feu Windows, puis saisir son adresse. Débrancher le câble réseau pendant une lecture et vérifier que l'antenne n'est pas touchée.

### Fader start et micro (06b, X32-02, CAR-04, X32-04)

```
X32Client (réception) ──▶ X32Channels ──▶ FaderStartService ──▶ Player / StudioPlayers ──▶ callback audio
                               └──▶ MicOnAir ──▶ bandeau        └──▶ événements lus par la fenêtre à 30 Hz
```

- `X32Client` demande les 32 faders, les touches ON et les liaisons dès la connexion, après `/xremote`, et redemande chaque seconde ce qui manque. `X32FaderState` porte les règles de seuil, sans réseau ni horloge. `X32Channels` garde l'état des tranches.
- `FaderStartService` agit sur le thread réseau. Cartouches : `TryPlay` et `TryPause`. Conducteur : la fenêtre publie 30 fois par seconde ce que chaque fader peut lancer (`DeckFaderPlan`). Le geste transmet ce départ par `StudioPlayers.StartRundownNow`, que le callback consomme une seule fois, sans verrou ni allocation. Refusé, il est perdu.
- La fenêtre apprend ensuite l'action faite et met à jour l'armement de la suite. Si elle est figée, le départ a lieu quand même, mais la suite n'est armée qu'à son retour.

**Mesure.** Le test `SimulatedFaderReachesTheRenderedBlockWithinTheTarget` mesure le délai entre le geste sur le simulateur et le premier bloc rendu avec du son, par blocs de 256 trames : médiane d'environ 11 ms, 95 % sous 16 ms sur le poste de développement. Le réseau réel et la sortie ASIO s'y ajoutent et restent à mesurer.

**Recette hors antenne.** Avec le simulateur : charger une cartouche, saisir `fader 13 0.8` puis `fader 13 0` et vérifier la lecture puis la pause. Saisir `panne`, `fader 13 0.8`, puis `reprise` : rien ne doit partir. Saisir `lier 13 1` : la cartouche 2 affiche « liée à la 13, ignorée ». Cocher la tranche micro 1, saisir `on 1 1` et `fader 1 0.7` : le bandeau passe à ON AIR. Au studio, refaire ces essais sur la vraie console dans les trois modes du conducteur, puis mesurer la latence réelle.

## Modèle de données (SQLite, principales tables)
| Table | Champs clés |
|---|---|
| `media` | id, path, hash, title, artist, album, year, genre, category_id, duration, cue_in, intro_end, segue, outro_start, fade_out, cue_out, loudness_lufs, peak_dbfs, intro_loop, bpm, valid_from/to, notes, missing |
| `category` | id, parent_id, name, color |
| `tag`, `media_tag` | étiquettes libres (migration 015, MED-16). Libellé normalisé et unique sans distinction de casse, association unique par média |
| `rundown` | conducteur enregistré (migration 008) : nom, `air_date` facultative, `modified_at` |
| `rundown_item` | ligne : id (GUID stable), position, `kind` (0 titre, 1 stop, 2 micro, 3 note, 4 commentaire), `media_id` (SET NULL), copie du titre, de l'artiste et de la durée, transition, `started_at` (nul = pas encore jouée). Le type MUSIQUE, JINGLE ou PUB vient de la catégorie du média. `fixed_time` (HH:MM:SS locale) et `fixed_mode` (0 dure, 1 souple), nuls ensemble (migration 009). Verrouillage et « à couper » : 11c. `ad_break_id`, `ad_break_media_id` et `ad_break_position` : son d'un écran du portail (POR-04), nuls sinon. |
| `presenter` | profil animateur du cart wall (CW-09, migration 020) : position, nom unique. Code d'accès à 6 chiffres haché (`access_code`, PER-08, migration 023, ADR-56). Sa suppression emporte ses pages (déclencheur) |
| `cart_page` | page : position (dans son profil), nom, `grid_columns` et `grid_rows` (1 à 8, 6 × 4 par défaut), `presenter_id` (migration 020, profil « Studio » par défaut) |
| `cart_button` | case (`page_id`, `grid_row`, `grid_column`) : `media_id` (SET NULL à la suppression du média). Une case hors grille est conservée. `button_mode` (0 one-shot, 1 boucle, 2 toggle, 3 redémarrage, migration 006) ; `lane` et `exclusive_group` (migration 019) ; `gain_db` (de -24 à +6, appliqué après la normalisation) et `color` (palette fixe, NULL = couleur de la catégorie), migration 020 |
| `cartridge_slot` | slot 1 à 8 (clé), `media_id` (SET NULL à la suppression du média), migration 007. La sortie est dans le réglage de routage, la tranche X32 dans `x32.channels.v1` (ADR-22) ; file d'attente (CAR-07) : étape suivante |
| `cartridge_queue` | `id`, `slot` 1 à 8, `position`, `media_id` (CASCADE à la suppression du média) : éléments à jouer après le titre courant, 10 au plus (CAR-07, migration 021). |
| `cartridge_option` | `slot` (clé), `looping`, `auto_next` : boucle et enchaînement automatique de la cartouche, conservés à l'éjection (CAR-08, CAR-09, migration 021). |
| `media_note` | `media_id` (clé, CASCADE à la suppression du média), `text` : note animateur du titre, absente quand elle est vide (MED-14, migration 022). |
| `clock_template` | modèle d'émission (CON-21, migration 027) : `name` unique sans casse, `target_ticks` (durée visée) |
| `clock_slot` | emplacement : `template_id` (CASCADE), `position`, `kind` (0 jingle, 1 titre, 2 pub, 3 chronique, 4 stop, 5 note), `label`, `duration_ticks`, `category_id` (SET NULL) |
| `azuracast_media` | copie de la médiathèque AzuraCast (migration 014, AZC-03, ADR-39) : station, `unique_id` (unique par station), `remote_id`, chemin, tags, longueur, cues tels qu'AzuraCast les donne (`fade_out` compté depuis la fin), `media_id` (titre local rattaché, unique par station, SET NULL à la suppression du média), `removed`, `seen_at` |
| `play_log` | as-run : media_id, started_at, ended_at, source (A/B/cart/cartouche) |
| `portal_play` | passage réel à envoyer au portail (POR-05, migration 033, ADR-86) : `event_id` du journal, adresse du portail, exécution (`session`), départ et durée entendue en ms (nulle tant qu'aucune position n'est écrite), `ended`, son du plan ou titre figé, lecteur, `rejection` (400 ou 409). Retiré à l'accusé |
| `portal_started` | écran publicitaire commencé (POR-17, migration 038, ADR-91) : élément du plan, départ. Écrit au départ, gardé 7 jours. |
| `media_portal` | son du portail doublant un `media` (POR-08, migration 034, ADR-87) : élément du plan (nul pour un son libre), place, son, `kind`, lancement, heure prévue, fin de fenêtre, expiration, `active`. |
| `rundown_portal` | conducteur chargé du portail (POR-11, migration 035, ADR-88) : émission, date, empreinte et lignes au chargement. Les lignes portent `portal_line_id`, `portal_state` et `portal_screen_id` dans `rundown_item`. |
| `setting` | clé/valeur JSON (routage, intégrations ; X32 : `x32.connection.v1` et `x32.channels.v1` ; bloc-notes d'émission : `regie.notes.v1` ; code Admin haché : `access.admin.v1` ; règles de génération automatique : `playlist.rules.v1`) |
Marqueurs stockés en **échantillons** ou ms (int64). Migrations : `src/AntennaLive.Data/Migrations/NNN_*.sql`.

Au démarrage, avant ouverture de la fenêtre, `StudioDatabase` active WAL sur `%ProgramData%\AntennaLive\studio.db` et applique les scripts embarqués dans une transaction. La version est conservée dans `PRAGMA user_version`. Ajouter un script numéroté à la suite sans modifier les précédents. La version 001 crée les réglages JSON et les catégories. Les autres tables suivront avec leurs modules.

Les accès SQLite se font hors des threads UI et audio. Pour une sauvegarde à chaud, appeler `BackupAsync` avec un nouveau chemin afin d’inclure les écritures validées du WAL. Protéger les secrets par DPAPI avant tout stockage.

## Diagnostics et export support

**Recette des sorties, hors antenne.** Sur la X32, isoler la paire choisie du Main L/R et des départs de diffusion. Dans **Réglages → Maintenance → Diagnostics**, écouter les deux canaux de la paire au casque de la console et contrôler les tranches. Refaire après permutation du routage. Pendant une tonalité, lancer une cartouche : le premier bloc de programme doit couper le test. Vérifier également l'arrêt à la fermeture de la fenêtre et le refus lorsque seule la sortie WASAPI est disponible.

**Recette Windows et support.** Comparer le plan dans les Options d'alimentation, les modes secteur et batterie dans Paramètres et la priorité dans le Gestionnaire des tâches. Une valeur USB indisponible peut dépendre du plan ou du pilote. Exporter le ZIP pendant que le journal est ouvert, puis contrôler le JSON et les fichiers dans `logs/`.

## Journalisation & robustesse
Serilog fichier roulant (`%ProgramData%\AntennaLive\logs`), aucun log dans le callback audio (ring buffer → flush différé). Le moteur reste dans le processus WPF (ADR-5). Un plantage du processus coupe la sortie locale. Le superviseur attend cinq secondes, puis relance le studio dans la même session, jusqu'à trois tentatives dans une fenêtre de cinq minutes. Le verrou d'instance studio reste détenu par l'application. Le conducteur rouvre à l'arrêt selon l'ADR-31.

### Relance et sauvegarde (14c, INS-08, INS-07)

**Réglages → Maintenance → Démarrer avec Windows** inscrit le chemin du superviseur au démarrage du compte Windows courant (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). La case est décochée par défaut. Un lancement manuel passe aussi par le superviseur. Ce réglage dépend du compte et de l'emplacement de l'exécutable.

`StudioBackupSchedule` crée une archive par jour de présence, dès le démarrage si l'archive du jour manque. Les tentatives suivantes sont espacées de cinq minutes. Les sept dernières archives automatiques restent dans `%ProgramData%\AntennaLive\backups`. **Sauvegarder maintenant** écrit l'archive à l'emplacement choisi. Le ZIP versionné contient la base SQLite, `station.json` et le logo local référencé lorsqu'ils existent. La base contient aussi les réglages et leurs secrets chiffrés. Sur un autre poste, ressaisir les identifiants protégés par DPAPI et vérifier les chemins des médias et le routage.

**Restaurer une sauvegarde** vérifie l'archive et l'intégrité de la base avant confirmation et redémarrage. Au prochain lancement, le studio détient le verrou d'instance et applique la restauration avant d'ouvrir SQLite. Il place d'abord les fichiers d'origine, y compris les fichiers annexes SQLite présents, dans la zone de restauration. Une interruption pendant l'installation reprend à partir des fichiers préparés. Si l'installation échoue, le studio réinstalle les originaux. Les fichiers précédents restent dans `.restore-previous/previous` jusqu'à la restauration suivante.

**Recette hors antenne.** Ouvrir un conducteur avec des lignes jouées, tuer uniquement le processus WPF, puis vérifier sa réouverture à l'arrêt. Quitter normalement et contrôler que le superviseur s'arrête. Tester les deux états de « Démarrer avec Windows » en fermant puis en rouvrant la session du compte studio. Créer une sauvegarde, changer un réglage, restaurer, puis vérifier le réglage, la charte et l'état du conducteur.
