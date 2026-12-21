# AUD : Moteur audio

Colonnes : ID · Prio · Cx (complexité 1-5) · Fonctionnalité : description.

## MVP

- **AUD-01** (Cx 4) **Sortie ASIO multicanal (X-USB)** : Exploitation des 32 sorties USB de la X32 : chaque lecteur sur sa voie. Pilote ASIO Behringer.
- **AUD-02** (Cx 3) **Matrice de routage** : Configuration lecteur → sortie physique (conducteur A/B, voies cart wall, cartouches, pré-écoute).
- **AUD-03** (Cx 3) **Pré-chargement des fichiers** : Décodage anticipé de l'élément suivant pour un démarrage instantané (zéro latence au fader start).
- **AUD-04** (Cx 4) **Moteur audio isolé de l'interface** : Thread / processus audio séparé : un ralentissement de l'interface ne provoque jamais de coupure à l'antenne.
- **AUD-05** (Cx 3) **Fondus et crossfades réglables** : Courbes et durées de fondu paramétrables globalement et par élément.
- **AUD-06** (Cx 2) **Rééchantillonnage automatique** : Lecture indifférente de fichiers en 44,1 / 48 kHz, mono ou stéréo, sans changement de vitesse.

## V1

- **AUD-07** (Cx 2) **Sortie WASAPI de secours** : Fonctionnement sur n'importe quelle carte son si la X32 n'est pas branchée (préparation, tests, autre radio).
- **AUD-08** (Cx 2) **Vumètres par lecteur** : Niveau de sortie de chaque lecteur affiché dans l'interface. *Livré en 10a (ADR-29) : lecteurs A et B, voie du cart wall, cartouches, et programme en mixage interne.*
- **AUD-09** (Cx 3) **Détection de blanc + secours** : *Livré en 14a (ADR-40).* La surveillance, désactivée par défaut, mesure le programme du mixage interne ou le Main L/R reçu de la X32 sur une paire USB choisie. Après un premier signal, un niveau sous le seuil sur les deux canaux pendant la durée réglée déclenche une alerte et la playlist locale **Secours** sur A. Réglages par défaut : -55 dBFS pendant 5 s.
- **AUD-10** (Cx 3) **Mixage interne (sans console)** : Mode où AntennaLive mixe lui-même tous les lecteurs sur une sortie programme : pour les radios sans X32. *Livré en 10a (ADR-29) et 10b (ADR-30) : carte du programme au choix, pré-écoute sur une carte de casque distincte, avec carte de secours facultative.*
- **AUD-11** (Cx 1) **Test des sorties** : Signal de test par voie pour vérifier le câblage et le routage X32.
- **AUD-12** (Cx 2) **Réglages Windows pour l'audio** : Vérification du mode d'alimentation, de la mise en veille USB et de la priorité du processus audio.

- **AUD-13** (Cx 3) **Limiteur de sécurité** : Limiteur sur chaque sortie pour éviter les saturations. *Livré en 23a (ADR-67) : limiteur à anticipation de 1 ms par paire stéréo (16 paires X-USB, programme du mixage interne), plafond -1 dBFS et relâchement 100 ms par défaut, voyant LIM.*
- **AUD-14** (Cx 4) **Traitement par catégorie** : Égaliseur / compression légers appliqués selon la catégorie (voix, musique, pub). *Livré en 23b (ADR-69) : profils Voix, Musique, Pub (coupe-bas, présence, compresseur) appliqués au décodage, choisis par catégorie avec héritage, réglables en mode Admin.*
- **AUD-15** (Cx 2) **Mesure de latence** : Latence de sortie mesurée et affichée dans la configuration. *Livré en 23a (ADR-67) : latence annoncée par les pilotes ASIO et WASAPI (programme et casque), retard du limiteur compris ; « non communiquée » si le pilote ne la donne pas.*
- **AUD-16** (Cx 2) **Varispeed sur les lecteurs A/B** : Vitesse de lecture réglable de -8 % à +8 % (tempo et hauteur bougent ensemble, comme le pitch d'une platine), même en cours de lecture, avec retour à 0 en un geste. Calcul par interpolation dans le rendu, sans allocation ni paquet. La durée affichée, les heures estimées (CON-04) et le minuteur de séquence (ANI-07) tiennent compte de la vitesse. *Livré en 23e (ADR-71) : interpolation cubique dans le callback, retour à 0 bit à bit identique au fichier, vitesse valable pour le passage en cours, curseur et bouton 0 % sur chaque lecteur (repliés en mode simplifié), restant, heures du conducteur, minuteur et état envoyé à OnAir-Desk en temps réel.*
- **AUD-17** (Cx 4) **Grille de temps (beat grid)** : Position de chaque temps et du premier temps de chaque mesure, calculée dans l'analyse de fond (ADR-8, ADR-58), avec correction des erreurs d'octave du BPM (174 lu 87). Indice de fiabilité par titre : un tempo qui dérive (enregistrement sans métronome) rend la grille non fiable. Grille affichée sur la forme d'onde (MED-08) et décalable à la main. *Livré en 23f (ADR-72) : tempo au centième, octave corrigée (×2 / ÷2, tempo connu), premier temps de mesure par les basses, fiabilité par cohérence des phases (seuil 0,85), grille réglée à la main stockée à part, dans l'éditeur de marqueurs.*
- **AUD-18** (Cx 4) **Enchaînement calé sur le temps** : En mode enchaînement, quand les deux grilles sont fiables et les tempos proches (écart réglable, 6 % par défaut, ou tempo double / moitié), le point de sortie de A tombe sur un temps, si possible en fin de phrase (8 ou 16 mesures). B démarre en phase, prend le tempo de A par varispeed (AUD-16) pendant le fondu, puis revient progressivement à son tempo d'origine. Sinon, repli sur le fondu classique (AUD-05). Option : fondu avec échange des basses (bass swap). *Livré en 23g (ADR-73) sans l'échange des basses, reporté en 23h : seul le Fondu du conducteur se cale ; premier temps de mesure du suivant sur une fin de phrase de 16 puis 8 mesures, sinon un premier temps de mesure, sinon un temps, départ avancé de 15 s au plus ; retour au tempo d'origine à 0,5 % par seconde ; réglage en mode Admin.*
- **AUD-19** (Cx 4) **Master tempo** : Changement de tempo sans changement de hauteur (time-stretch), traité en avance dans le thread de décodage, jamais dans le callback audio. Remplace le varispeed quand la variation de hauteur gêne à l'écoute. Choix de l'algorithme à trancher (question ouverte 7 de `DECISIONS.md`).
