# Roadmap

MVP = faire un direct complet au studio (60 fonctionnalités, charge ≈121). V1 = confort/fiabilité (64, ≈138). V2 = extras (50, ≈128). Complexité : 1 = quelques heures, 3 = quelques soirées, 5 = plusieurs semaines.

## Estimation (14/12/2026)
Base : complexité convertie en heures (1 = 3 h, 2 = 6 h, 3 = 10 h, 4 = 20 h, 5 = 40 h) + 40 % (intégration, débogage audio, tests X32 réelle, finitions UI). Fourchette ±30 %, à recaler après les étapes 01a à 01c.

| Version | Fonctionnalités | Charge brute | Développeur seul | Avec Claude Code (temps humain) | Sessions |
|---|---|---|---|---|---|
| MVP | 60 | ~390 h | ~545 h | ~185 h | 24 |
| V1 | 64 | ~450 h | ~635 h | ~225 h | ~25 |
| V2 | 50 | ~465 h | ~650 h | ~230 h | ~20 |
| Total | 174 | ~1 300 h | ~1 830 h | ~640 h | ~68 |

Durée calendaire avec Claude Code :

| Rythme | MVP | V1 | V2 | Total |
|---|---|---|---|---|
| ~6 h/semaine | ~7 mois | ~9 mois | ~9 mois | ~2 ans |
| ~10 h/semaine | ~4-5 mois | ~5-6 mois | ~5-6 mois | ~15 mois |
| ~20 h/semaine | ~2-3 mois | ~3 mois | ~3 mois | ~8 mois |

Cible à ~10 h/semaine : MVP utilisable en direct vers avril-mai 2027, V1 fin 2027, V2 courant 2028.

Risques : moteur audio (01a à 01c, prévoir +50 %), tests au studio non compressibles, travail parallèle sur OnAir-Desk (étapes 🔗, +10-15 %, non compté), fidélité de l'UI WPF à la maquette, quota hebdomadaire si plusieurs étapes 🧠 la même semaine.

## MVP : sous-étapes dans l'ordre
Une sous-étape = une session = une PR (≤ 3 fonctionnalités). Cocher `[x]` une fois fusionnée. 🧠 = demande le modèle le plus capable (audio temps réel, threads, protocoles).

| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 00a | Solution, projets, DI, Serilog, CI build/test | INS-02 INS-04 INS-05 |
| [x] | 00b | SQLite WAL + migrations + repositories | INS-01 INS-03 |
| [x] | 01a 🧠 | Player + thread audio + WASAPI (dev sans X32, avancé de V1) | AUD-04 AUD-07 AUD-06 |
| [x] | 01b 🧠 | ASIO X-USB, matrice de routage | AUD-01 AUD-02 |
| [x] | 01c 🧠 | Pré-chargement, fondus / crossfades | AUD-03 AUD-05 |
| [x] | 02a | Import, tags, catégories | MED-01 MED-02 MED-03 |
| [x] | 02b | Recherche, pré-écoute, analyse de fond | MED-04 MED-06 MED-07 |
| [x] | 02c | Marqueurs de lecture | MED-05 |
| [x] | 03a | Lecteurs A/B, bandeau, compteur d'intro | CON-01 CON-02 CON-03 |
| [x] | 03b 🧠 | Enchaînements, modes Manuel/Assisté/Auto, heures estimées | CON-05 CON-06 CON-04 |
| [x] | 03c | Glisser-déposer, PFL, mettre en tête | CON-07 CON-08 CON-09 |
| [x] | 03d | Fin de titre, durée totale, éléments joués | CON-10 CON-11 CON-12 |
| [x] | 04a | Grille, pages, états de bouton | CW-01 CW-02 CW-03 |
| [x] | 04b | Modes de bouton, fondu à l'arrêt, DnD | CW-04 CW-05 CW-06 |
| [x] | 05a | Cartouches, chargement, sortie dédiée | CAR-01 CAR-02 CAR-03 |
| [x] | 05b | Alertes de fin, lecture de secours | CAR-05 CAR-06 |
| [x] | 06a 🧠 | Simulateur X32, OSC + statut, affectation tranches | X32-05 X32-01 X32-03 |
| [x] | 06b 🧠 | Fader start (lecteurs + cartouches), ON AIR micro | X32-02 CAR-04 X32-04 |
| [x] | 07a | Multi-écrans, tactile | PER-01 PER-02 |
| [x] | 07b | Horloge, compteur de parole, bouton panique | ANI-01 ANI-02 ANI-03 |
| [x] | 07c | Habillage antenne : thème unique, charte de la station, bandeau complet, conducteur (avancé de V1, cible dans `UI.md`) | PER-04 PER-03 |
| [x] | 07d | Habillage antenne : cart wall, cartoucheur, migration des fenêtres restantes sur le thème (cible dans `UI.md`) | PER-04 |
| [x] | 08a | Mode autonome, liaison sécurisée, mode dégradé | AZC-01 OAD-04 OAD-05 |
| [x] | 08b 🔗 | Connecteur OnAir-Desk, track temps réel, ON AIR + webhooks | OAD-01 OAD-02 OAD-03 |
| [ ] | 09 | Recette MVP : 1 h sur X32 réelle, zéro blanc, fader start < 20 ms, coupure réseau sans impact (différée : attend la réception de la X32) | |

🔗 = nécessite une modification d'OnAir-Desk en parallèle (prompt fourni par Claude).

## V1 : sous-étapes dans l'ordre
Mêmes règles que le MVP. La V1 démarre sans attendre la recette 09, différée jusqu'à la réception de la X32. ⏳ = exige la X32 réelle : à faire après la recette 09, sans bloquer les étapes suivantes. `AUD-07` et `PER-03` sont déjà livrées (01a, 07c).

| | Étape | Contenu | IDs |
|---|---|---|---|
| [x] | 10a 🧠 | Mixage interne sans console (cart wall, cartouches audibles sans X32), vumètres | AUD-10 AUD-08 |
| [x] | 10b | Choix de la carte son du programme, seconde carte pour la pré-écoute au casque (PFL sans X32) | AUD-10 (suite) |
| [x] | 11a | Conducteur enregistré et préparé à l'avance, éléments spéciaux | CON-16 CON-13 |
| [x] | 11a bis | Export et import d'un conducteur en fichier, pour le préparer sur un autre PC | CON-16 (suite) |
| [x] | 11b 🧠 | Heures fixes dures / souples, compteur jusqu'à la prochaine | CON-14 CON-15 |
| [x] | 11c | Avance / retard, éléments verrouillés, éléments à couper | CON-20 CON-18 CON-19 |
| [x] | 11d | Log de diffusion (as-run), historique par élément | CON-17 MED-15 |
| [x] | 12a 🧠 | Normalisation loudness à la lecture, cue in / cue out automatiques | MED-10 MED-09 |
| [x] | 12b | Éditeur de marqueurs avec forme d'onde, forme d'onde sur les lecteurs A/B | MED-08 |
| [x] | 13a | Client AzuraCast et simulateur, Now Playing H24, contrôle de prise d'antenne | AZC-02 AZC-06 |
| [x] | 13b | Prise / rendu d'antenne, envoi des métadonnées du direct | AZC-05 AZC-04 |
| [x] | 13c | Synchronisation de la médiathèque AzuraCast | AZC-03 |
| [x] | 14a 🧠 | Détection de blanc et lancement du secours | AUD-09 |
| [x] | 14b | Test des sorties, réglages Windows, export des journaux | AUD-11 AUD-12 INS-11 |
| [x] | 14c 🧠 | Relance automatique avec reprise de l'état, sauvegarde / restauration | INS-08 INS-07 |
| [x] | 15a | Étiquettes libres, décennie automatique | MED-16 MED-17 |
| [x] | 15b | Dossiers surveillés, dates de validité, glisser depuis l'Explorateur | MED-11 MED-13 MED-18 |
| [x] | 15c | Fichiers manquants, contrôle à l'import | MED-12 MED-19 |
| [x] | 15d | Tags audio enrichis et affichage artiste / titre dans le studio | MED-29 |
| [ ] | 16a 🔗 | Contrat d'API versionné, position de lecture exacte, signal direct / hors direct | OAD-11 OAD-06 OAD-07 |
| [ ] | 16b 🔗 | Import du conducteur OnAir-Desk, heures réelles de passage | OAD-08 OAD-10 |
| [ ] | 16c 🔗 | Médiathèque AntennaLive comme bibliothèque OnAir-Desk | OAD-09 |
| [ ] | 16d 🧠 | Retour H24 AzuraCast lancé à la montée du fader de la tranche X32 dédiée ou à l'activation du PFL. Retour isolé du programme et de l'encodeur, avec état « Connexion en cours », voyant de réception audio et alerte en cas de perte du flux pendant l'écoute | AZC-12 |
| [ ] | 17a 🧠 | Voies A à D, groupes exclusifs | CW-07 CW-12 |
| [ ] | 17b | Pages par animateur, verrouillage, gain et couleur par bouton | CW-09 CW-10 CW-11 |
| [ ] | 17c | File d'attente par cartouche, chargement du suivant, boucle | CAR-07 CAR-08 CAR-09 |
| [ ] | 17d | Raccourcis clavier configurables, déclenchement clavier / Stream Deck | PER-07 CW-08 |
| [ ] | 18a | Colonne régie du 24" : chrono / minuteur, bloc-notes, notes par titre | ANI-04 ANI-05 MED-14 |
| [ ] | 18b | Minuteur de séquence, backtiming de fin d'émission | ANI-07 ANI-08 |
| [ ] | 18c | Disposition des écrans réglable, thème clair et taille de police (reliquat de 07d) | PER-05 PER-04 |
| [ ] | 19a ⏳ | Touches User Assign, déclenchement par touche ON de tranche | X32-06 X32-07 |
| [ ] | 19b 🧠 ⏳ | Enregistrement de l'émission depuis la sortie programme X32 | ANI-06 |
| [ ] | 20a | Assistant de premier lancement | PER-06 |
| [ ] | 20b | Installeur Windows, publication à chaque tag de version | INS-06 INS-10 |
| [ ] | 20c | Guide animateur, guide d'installation et d'administration | INS-09 |
| [ ] | 20d ⏳ | Recette V1 : émission complète avec heures fixes, bascule H24, blanc provoqué, relance après plantage, installation sur un poste vierge. Vérifier la montée et la baisse du fader de retour H24, le PFL et l'absence de retour dans l'encodeur. Avec un flux lent à démarrer, lever le fader et vérifier que « Connexion en cours » s'affiche sans alerte, puis que le voyant de réception s'allume dès que l'audio est décodé. Pendant le direct, couper le flux de retour H24 en cours d'écoute et vérifier que le voyant de réception audio s'éteint, que l'alerte s'affiche et que le direct continue sans interruption | AZC-12 (recette) |

35 étapes de développement et une recette, contre ~25 sessions estimées : à recaler après le lot 11.

Raisons de l'ordre :
- **10a d'abord** : sans X-USB, seul le lecteur A était audible (ADR-10). Le mixage interne (ADR-29) permet d'essayer à l'oreille les étapes suivantes avant l'arrivée de la X32.
- **11a avant 11b à 11d** : le conducteur n'était pas enregistré en base, et le verrouillage, les heures fixes et l'avance / retard s'appuient sur ces données.
- **11d avant 16b** (heures réelles), **12a avant 17b** (gain à la lecture), **13b avant 16a** (signal direct), **15a avant 16c** (recherche par étiquette).

Modifications d'OnAir-Desk (🔗), vérifiées dans ses sources le 17/12/2026 (version 0.12.1, contrat identique à `docs/api/`) : seules 16a, 16b et 16c en demandent. Le corps `State` refuse tout champ inconnu et toute version autre que 1 : livrer OnAir-Desk d'abord, en acceptant encore la version 1.

| Étape | Déjà en place dans OnAir-Desk | À y ajouter |
|---|---|---|
| 16a | Avance, recul et reprise : chaque envoi recale l'heure de début. Bascule direct / H24 automatique par AzuraCast (`is_live`) | Version 2 de `State` : état en pause (contrat, `Track`, calculs de temps, écran studio), signal `live` (aujourd'hui seul celui de la source hors direct est lu) |
| 16b | Conducteur avec identifiant stable par élément, élément à couper, heure de fin imposée. Titre musical déjà pointé à l'heure réelle si artiste et titre sont identiques | Lecture du conducteur avec le jeton `antennalive` (aujourd'hui réservée aux comptes et à l'écran studio), identifiant de l'élément dans `State` pour pointer aussi jingles, pubs et chroniques |
| 16c | Recherche de titres dans la base RadioDJ seulement, si RadioDJ est une source active | Recherche dans la médiathèque AntennaLive (route et sélecteur de titres), étiquettes comprises |

Sans modification d'OnAir-Desk : 13b (la bascule suit déjà AzuraCast), 11c et 18b (avance / retard, séquence et backtiming y existent déjà : reprendre les mêmes règles et seuils pour que les deux écrans concordent).

À trancher au début de l'étape (en plus des questions ouvertes de `DECISIONS.md`) :
- ~~**10b** : comportement si la carte du casque disparaît en direct~~ : tranché, carte de secours puis coupure de la pré-écoute (ADR-30).
- ~~**12a** : boucle du cue in tant que l'animateur parle~~ : tranché, boucle d'intro au micro ou au bouton (ADR-35).
- **14c** : maintien du moteur audio dans l'application WPF et superviseur séparé (ADR-5, ADR-42).
- **16a** : priorité entre le signal direct d'AntennaLive et celui d'AzuraCast s'ils se contredisent.
- **16b** : heures fixes. Dans OnAir-Desk, ce sont des horaires de la station, pas des lignes du conducteur, sans notion dure / souple : les importer ou les garder propres à AntennaLive (`OAD-08` les suppose dans le conducteur).
- **16c** : OnAir-Desk interroge AntennaLive (premier port ouvert sur le poste studio, réseau interne, jeton) ou AntennaLive lui envoie son catalogue (aucun port ouvert).
- **17b** : profil animateur minimal, sans comptes ni droits (`PER-08`, V2).
- **17d** : Stream Deck par raccourcis clavier ou par paquet dédié (accord requis).
- **18b** : séquence = élément en cours comparé à sa durée prévue, comme dans OnAir-Desk (à confirmer).
- **20b** : Inno Setup ou MSIX ; licence (`INS-12`) avant toute diffusion hors de la station.

## V2
Voir `docs/features/*.md`, section V2. Hors périmètre actuel : `ANI-09`, `AZC-07`, `PER-12`, `INS-15` (Plus tard), `AZC-09` (Non), `INS-12` licence (À discuter).
