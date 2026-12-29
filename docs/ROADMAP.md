# Roadmap

Le MVP permet de faire un direct complet au studio (60 fonctionnalités, 121 points de complexité). La V1 couvre le confort, la fiabilité et les 50 fonctionnalités avancées initialement prévues en V2 (126 fonctionnalités au total, 295 points). Complexité : 1 = quelques heures, 3 = quelques soirées, 5 = plusieurs semaines.

## Estimation de l'ensemble du périmètre

Base : complexité convertie en heures (1 = 3 h, 2 = 6 h, 3 = 10 h, 4 = 20 h, 5 = 40 h), puis +40 % pour le scénario en solo (intégration, débogage audio, tests X32 réelle, finitions UI). Fourchette indicative de ±30 %. Le temps humain assisté reprend le ratio de l'estimation initiale, autour de la moitié de la charge brute.

| Version | Fonctionnalités | Charge brute | Développeur seul | Temps humain avec assistance | Sessions planifiées |
|---|---|---|---|---|---|
| MVP | 60 | ~390 h | ~545 h | ~185 h | 25 |
| V1 | 126 | ~1 000 h | ~1 400 h | ~505 h | 77 |
| Total | 186 | ~1 390 h | ~1 945 h | ~690 h | 102 |

Durée indicative à partir du démarrage de chaque lot, au rythme indiqué :

| Rythme | MVP | V1 | Total si les lots se suivent |
|---|---|---|---|
| ~6 h/semaine | ~7 mois | ~18 mois | ~25 mois |
| ~10 h/semaine | ~4-5 mois | ~11 mois | ~15 mois |
| ~20 h/semaine | ~2-3 mois | ~5-6 mois | ~8 mois |

Risques : tests studio et disponibilité des consoles et contrôleurs, travail parallèle sur OnAir-Desk (étapes 🔗, +10-15 % non comptés), charge audio des traitements et de la capture, formats de relevés et prérequis de signature. Les heures couvrent les lots complets. La date de sortie dépend du travail restant, du rythme réel et de la recette sur matériel.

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
Mêmes règles que le MVP. La V1 démarre sans attendre la recette 09, différée jusqu'à la réception de la X32. ⏳ = exige la X32 réelle : à faire après la recette 09, sans bloquer les étapes suivantes. Décision du 2026-12-20 : les étapes 19a à 19e (fonctions X32 avancées) et 20a à 20d (assistant, installeur, guides, recette intermédiaire) sont reportées après 27a, pour ne pas packager un produit inachevé ; la suite immédiate est 21a. Leurs numéros sont conservés. `AUD-07` et `PER-03` sont déjà livrées (01a, 07c).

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
| [x] | 16a 🔗 | Contrat d'API versionné, position de lecture exacte, signal direct / hors direct | OAD-11 OAD-06 OAD-07 |
| [x] | 16b 🔗 | Import du conducteur OnAir-Desk, heures réelles de passage | OAD-08 OAD-10 |
| [x] | 16c 🔗 | Médiathèque AntennaLive comme bibliothèque OnAir-Desk | OAD-09 |
| [x] | 16d 🧠 | Retour H24 AzuraCast lancé à la montée du fader de la tranche X32 dédiée ou à l'activation du PFL. Retour isolé du programme et de l'encodeur, avec état « Connexion en cours », voyant de réception audio et alerte en cas de perte du flux pendant l'écoute | AZC-12 |
| [x] | 17a 🧠 | Voies A à D, groupes exclusifs | CW-07 CW-12 |
| [x] | 17b | Pages par animateur, verrouillage, gain et couleur par bouton | CW-09 CW-10 CW-11 |
| [x] | 17c | File d'attente par cartouche, chargement du suivant, boucle | CAR-07 CAR-08 CAR-09 |
| [x] | 17d | Raccourcis clavier configurables, déclenchement clavier / Stream Deck | PER-07 CW-08 |
| [x] | 18a | Colonne régie du 24" : chrono / minuteur, bloc-notes, notes par titre | ANI-04 ANI-05 MED-14 |
| [x] | 18b | Minuteur de séquence, backtiming de fin d'émission | ANI-07 ANI-08 |
| [x] | 18c | Disposition des écrans réglable, thème clair et taille de police (reliquat de 07d) | PER-05 PER-04 |
| [x] | 21a | Comptes et droits Admin / Animateur, avec reprise du profil utilisé pour les pages en 17b | PER-08 |
| [x] | 21b | Mode simplifié, thème haut contraste, interface FR / EN | PER-10 PER-11 PER-09 |
| [x] | 21c | Métadonnées de droits, pochettes, détection BPM en arrière-plan | MED-22 MED-21 MED-20 |
| [x] | 21d | Détection des doublons et regroupement des versions d'un même titre | MED-23 MED-27 |
| [x] | 21e | Recherche tolérante aux fautes, filtres sauvegardés | MED-26 MED-25 |
| [x] | 21f | Import / export CSV, import M3U / PLS | MED-24 MED-28 |
| [x] | 22a | Annuler / rétablir les modifications, impression / PDF du conducteur | CON-24 CON-27 |
| [x] | 22b | Modèles d'émission et horloges | CON-21 |
| [x] | 22c 🧠 | Génération automatique selon les règles de rotation et de séparation | CON-22 |
| [x] | 22d 🧠 | Remplacement rapide et ajustement à la prochaine heure fixe | CON-25 CON-23 |
| [x] | 22e | Répétition hors antenne, sans impact sur le journal de diffusion | CON-26 |
| [x] | 23a 🧠 | Limiteurs de sortie, mesure de latence | AUD-13 AUD-15 |
| [x] | 23b 🧠 | Traitement par catégorie, atténuation par déclenchement de jingle | AUD-14 CW-13 |
| [x] | 23c | Import / export de pages du cart wall | CW-14 |
| [x] | 23e 🧠 | Varispeed ±8 % sur les lecteurs A/B, même en cours de lecture, durées et heures estimées recalculées | AUD-16 |
| [x] | 23f 🧠 | Grille de temps dans l'analyse de fond, correction d'octave du BPM, indice de fiabilité, affichage et réglage sur la forme d'onde | AUD-17 |
| [x] | 23g 🧠 | Enchaînement calé sur le temps et la phrase, alignement de tempo par varispeed puis retour au tempo d'origine, repli sur le fondu classique | AUD-18 |
| [x] | 23h 🧠 | Master tempo (time-stretch hors du callback), selon la question ouverte 7 ; échange des basses (bass swap) pendant l'enchaînement calé, reporté de 23g | AUD-19 AUD-18 |
| [ ] | 24a 🧠 ⏳ | Voyant ON AIR physique, rappel de scène et vumètres X32. Valider sur console et relais compatibles | X32-08 X32-09 X32-12 |
| [ ] | 24b 🧠 | Profils XR18 / XR12 / M32, avec recette sur les modèles pris en charge | X32-10 |
| [ ] | 24c 🧠 | Fader start MIDI et GPIO, avec recette sur contrôleurs et boîtier USB | X32-11 X32-13 |
| [x] | 24d | Main courante horodatée, rattachée au journal de l'émission | ANI-11 |
| [x] | 24e 🧠 | Télécommande web sur le réseau local, avec accès limité aux commandes prévues | ANI-10 |
| [x] | 25a | Historique du direct côté AzuraCast et affichage de la grille H24 | AZC-08 AZC-11 |
| [x] | 25b | Envoi des nouveaux médias vers AzuraCast et vérification de leur resynchronisation | AZC-10 |
| [x] | 25c 🔗 | Simulateur AntennaLive pour les essais de bout en bout avec OnAir-Desk | OAD-15 |
| [x] | 25d 🔗 | Messages, ordres rapides et accusé « Vu », accès aux liners | OAD-12 OAD-13 |
| [x] | 25e 🔗 | Étiquettes et notes partagées, avec règles de synchronisation | OAD-14 |
| [x] | 26a | Top des titres et artistes, part de titres francophones | STA-01 STA-02 |
| [ ] | 26b ⏳ | Cumul du temps de parole par émission, vérifié avec la X32 | STA-03 |
| [ ] | 26c | Relevés SACEM / SCPP / SPPF après confirmation des formats attendus | STA-04 |
| [ ] | 26d | Rapport PDF d'émission : titres, heures réelles, incidents et temps de parole | STA-05 |
| [x] | 27a | Supervision locale de l'audio, de la X32 et d'AzuraCast | INS-14 |
| [x] | 29a | Portail : association, horloge, plan et copies des sons | POR-01 POR-02 POR-03 |
| [x] | 29b 🧠 | Portail : écrans publicitaires au conducteur | POR-04 |
| [x] | 29c 🧠 | Portail : passages réels et état du studio. Pas de mise en service du portail avant cette étape | POR-05 POR-06 |
| [x] | 29d 🧠 | Portail : chroniques en médiathèque (livrée avec 29e en une session) | POR-07 POR-08 POR-09 |
| [x] | 29e 🧠 | Portail : conducteurs du portail | POR-10 POR-11 POR-12 |
| [x] | 29f 🧠 | Portail : alertes de dernière minute, révision appliquée, marqueurs | POR-13 POR-14 POR-15 |
| [x] | 29g | Portail : éléments gardés (`keptItems`), changement inconnu | POR-13 POR-14 |
| [x] | 29h 🧠 | Portail : un écran passé par le studio ou par le H24, jamais les deux, même pendant une coupure | POR-16 POR-17 POR-18 |
| [x] | 32a | Icône de l'application : exécutable, fenêtres, barre des tâches | PER-13 |
| [x] | 32b | Contrôles modernes : ascenseurs, listes déroulantes, champs de saisie, menus et infobulles | PER-14 |
| [x] | 32c 🧠 | Réglages réunis derrière un seul bouton | PER-15 |
| [x] | 32d | Conducteur allégé : mode en trois boutons, menu Ajouter, actions de la ligne sélectionnée | PER-16 |
| [x] | 32e | Cart wall, cartoucheur et médiathèque alignés sur le nouveau style | PER-17 |
| [ ] | 19a ⏳ | Touches User Assign, déclenchement par touche ON de tranche | X32-06 X32-07 |
| [ ] | 19b 🧠 ⏳ | Enregistrement de l'émission depuis la sortie programme X32 | ANI-06 |
| [x] | 23d 🧠 | Enregistreur rapide avec rechargement dans une cartouche | CAR-10 |
| [x] | 30a 🧠 | Réécoute antenne : tampon antenne local | ANI-12 |
| [x] | 30b | Réécoute antenne : découpage, pré-écoute et envoi en cartouche | ANI-13 |
| [x] | 30c 🔗 | Réécoute antenne : archive du portail comme seconde source | ANI-14 |
| [ ] | 31a 🧠 | Émissions enregistrées : mode enregistrement et parties (après 19b) | ENR-01 ENR-02 |
| [ ] | 31b | Émissions enregistrées : export MP3 et liste des titres, dépôt manuel possible | ENR-03 |
| [ ] | 31c 🧠 🔗 | Émissions enregistrées : envoi et suivi au portail (après les étapes 18a à 18c du portail) | ENR-04 ENR-05 |
| [ ] | 19c ⏳ | Adaptation X32 Compact, lecture et synchronisation des Scribble Strips | X32-20 X32-14 X32-15 |
| [ ] | 19d ⏳ | Retour d'état en direct et profils de Scribble Strips par émission / animateur | X32-16 X32-17 |
| [ ] | 19e 🧠 ⏳ | Envoi de presets / configuration et sauvegarde / restauration de la X32 | X32-18 X32-19 |
| [ ] | 19f ⏳ | Atténuation par la console en option (porte en mode DUCK), variante de CW-13 | X32-21 |
| [ ] | 20a | Assistant de premier lancement | PER-06 |
| [ ] | 20b | Installeur Windows, publication à chaque tag de version | INS-06 INS-10 |
| [ ] | 20c | Guide animateur, guide d'installation et d'administration | INS-09 |
| [ ] | 20d ⏳ | Recette studio intermédiaire : émission complète avec heures fixes, bascule H24, blanc provoqué, relance après plantage, installation sur un poste vierge. Vérifier la montée et la baisse du fader de retour H24, le PFL et l'absence de retour dans l'encodeur. Avec un flux lent à démarrer, lever le fader et vérifier que « Connexion en cours » s'affiche sans alerte, puis que le voyant de réception s'allume dès que l'audio est décodé. Pendant le direct, couper le flux de retour H24 en cours d'écoute et vérifier que le voyant de réception audio s'éteint, que l'alerte s'affiche et que le direct continue sans interruption | AZC-12 (recette) |
| [ ] | 27b | Signature des exécutables et version portable | INS-16 INS-17 |
| [ ] | 27c | Vérification de version et mise à jour en préservant la base et la configuration | INS-13 |
| [ ] | 28 ⏳ | Recette finale V1 : rejouer 20d, préparer et répéter un conducteur, vérifier profils, télécommande et échange régie, mesurer l'audio, juger les enchaînements calés et le varispeed à l'oreille sur des titres récents et anciens, valider les périphériques pris en charge et les relevés, puis essayer installation signée, mise à niveau et version portable. Actualiser les guides avant publication. Vérifier les modes dégradés en cours de direct | |

Les étapes 21 à 27 couvrent les fonctionnalités reprises de la V2. La recette 20d vérifie le premier périmètre en studio. La recette 28 valide la V1 complète avant publication.

Les étapes 30a à 30c (réécoute antenne, par exemple pour trancher un litige de jeu) sont ajoutées le 28/12/2026, hors des estimations ci-dessus.

Les étapes 31a à 31c (émissions enregistrées au studio) sont ajoutées le 28/12/2026, hors des estimations ci-dessus. 19b en est le prérequis (capture longue de la sortie programme) et dépend de la source d'enregistrement ([enr.md](features/enr.md)). 31b suffit pour enregistrer et déposer à la main ; 31c attend que le portail sache recevoir et diffuser.

Les étapes 29a à 29h (liaison AzuraPortail) sont ajoutées le 24/12/2026, hors des estimations ci-dessus, et faites avant le bloc reporté.

Les étapes 32a à 32e (icône et refonte visuelle) sont ajoutées le 28/12/2026, hors des estimations ci-dessus. 32a ne dépend pas de l'installeur (20b), qui réutilisera son icône. 32b passe avant 32c à 32e, qui réutilisent ses contrôles. L'ensemble précède les guides (20c), pour ne pas avoir à les réécrire.

Raisons de l'ordre :
- **10a d'abord** : sans X-USB, seul le lecteur A était audible (ADR-10). Le mixage interne (ADR-29) permet d'essayer à l'oreille les étapes suivantes avant l'arrivée de la X32.
- **11a avant 11b à 11d** : le conducteur n'était pas enregistré en base, et le verrouillage, les heures fixes et l'avance / retard s'appuient sur ces données.
- **11d avant 16b** (heures réelles), **12a avant 17b** (gain à la lecture), **13b avant 16a** (signal direct), **15a avant 16c** (recherche par étiquette).
- **17b avant 19d et 21a**, puis **21a avant 24e** : pages par animateur, profils de Scribble Strips, droits définitifs et accès à la télécommande.
- **21e et 22b avant 22c** : filtres de médiathèque et horloges disponibles pour la génération automatique. **11b et 22a avant 22d** : heures fixes et annulation des ajustements. **19b avant 23d** : réutiliser la capture audio ; 23d est donc placée juste après 19b, dans le bloc reporté. Finalement faite avant 19b le 28/12/2026 (ADR-92) : 19b réutilisera sa capture.
- **11d avant 24d, 25a et 26a** (journal de diffusion), **21c avant 26c** (métadonnées de droits), **24d et 26b avant 26d** (incidents et temps de parole).
- **16a à 16c avant 25c à 25e** : contrats et identifiants communs, puis essais de bout en bout. **13c avant 25b** : s'appuyer sur le lien entre les deux médiathèques.
- **Report du 2026-12-20** : ordre réel 21 à 26, 27a, 19a à 19f (avec 23d), 20a à 20d, 27b, 27c, 28.
- **Tempo et enchaînements calés (23e à 23h, ajoutés le 2026-12-20)** : dans le bloc audio, après 23a à 23c, donc avant les guides et les recettes 20d et 28. **23e avant 23g** (l'alignement de tempo réutilise le varispeed), **23f avant 23g** (le calage demande la phase, pas seulement le BPM), **23g avant 23h** (juger à l'oreille si la variation de hauteur gêne avant d'ajouter le time-stretch).
- **20b avant 27b**, puis **27b avant 27c** : partir des artefacts de publication et éprouver la mise à jour des versions signées. La recette 28 suit 20d, les validations matérielles et les étapes 21 à 27.

Modifications d'OnAir-Desk (🔗), relevées initialement dans la version 0.12.1 le 17/12/2026. Les versions 0.13.0, 0.14.0 et 0.15.0 ont livré respectivement les échanges de 16a, 16b et 16c. Le contrat dans `docs/api/` reprend la 0.15.0. Il accepte les états v1 à v3 et le catalogue v1.

| Étape | Déjà en place dans OnAir-Desk | À y ajouter |
|---|---|---|
| 16a | Position du rendu, pause/reprise et signal de prise/rendu publiés après négociation v1/v2 | Livré en 0.13.0 : état v2 compatible v1, compteurs figés en pause et priorité au `live` AntennaLive pendant 45 s |
| 16b | Conducteur avec identifiant stable par élément, élément à couper, heure de fin imposée | Livré en 0.14.0 : lecture du conducteur avec le jeton `antennalive`, référence de ligne dans l'état v3 et pointage idempotent par passage audio |
| 16c | Publication optionnelle du catalogue par un seul poste désigné | Livré en 0.15.0 : copie SQLite et recherche par titre, artiste, année et étiquettes dans le sélecteur du conducteur |

Les étapes 25c à 25e demandent aussi un travail coordonné avec OnAir-Desk. Vérifier les interfaces existantes au démarrage de chaque étape, documenter les échanges dans `docs/api/` et préparer le prompt pour le dépôt OnAir-Desk. Fixer la source des étiquettes et des notes partagées en 25e.

Sans modification d'OnAir-Desk : 13b (la bascule suit déjà AzuraCast), 11c et 18b (avance / retard, séquence et backtiming y existent déjà : reprendre les mêmes règles et seuils pour que les deux écrans concordent).

À trancher au début de l'étape (en plus des questions ouvertes de `DECISIONS.md`) :
- ~~**10b** : comportement si la carte du casque disparaît en direct~~ : tranché, carte de secours puis coupure de la pré-écoute (ADR-30).
- ~~**12a** : boucle du cue in tant que l'animateur parle~~ : tranché, boucle d'intro au micro ou au bouton (ADR-35).
- **14c** : maintien du moteur audio dans l'application WPF et superviseur séparé (ADR-5, ADR-42).
- **16a** : priorité tranchée dans l'ADR-45. AntennaLive prime tant que son signal v2 a moins de 45 s. À 45 s, AzuraCast prend le relais.
- **16b** : décision dans l'ADR-46. Les horaires de station restent dans OnAir-Desk. L'heure de fin du conducteur est importée comme objectif de déroulé.
- **16c** : décision dans l'ADR-47. AntennaLive publie le catalogue en HTTPS sortant. OnAir-Desk interroge sa copie locale.
- ~~**17b** : profil animateur minimal, sans comptes ni droits~~ : comptes et droits livrés en 21a (ADR-56).
- **17d** : décision dans l'ADR-52. Le Stream Deck est un clavier (aucun paquet), pas de touche globale, panique en appui long.
- ~~**18b** : séquence = élément en cours comparé à sa durée prévue~~ : tranché, comme dans OnAir-Desk, seuils repris (ADR-54).
- ~~**23e** : vitesse mémorisée par titre ou seulement pour le passage en cours ; effet sur le journal de diffusion et les relevés (durée réelle)~~ : passage en cours, journal inchangé (il ne garde aucune durée) (ADR-71).
- ~~**23g** : écart de tempo maximal accepté par défaut ; vitesse du retour au tempo d'origine ; échange des basses inclus ou reporté~~ : 6 % (de 0 à 8), retour à 0,5 % par seconde (de 0,1 à 2), échange des basses reporté en 23h (ADR-73).
- ~~**23h** : algorithme et paquet (question ouverte 7 de `DECISIONS.md`) ; coupure et durée de l'échange des basses~~ : WSOLA écrit dans le projet, aucun paquet ; MT actif à chaque titre ; coupure 200 Hz, bascule d'un temps (ADR-74).
- **20b** : Inno Setup ou MSIX ; embarquer le runtime ASP.NET Core (télécommande, ADR-76) ; licence (`INS-12`) avant toute diffusion hors de la station.

## Hors périmètre et décisions ouvertes

- **Plus tard** : messages auditeurs (`ANI-09`), encodeur intégré (`AZC-07`), multi-studios (`PER-12`), base réseau (`INS-15`).
- **Non** : requêtes auditeurs AzuraCast (`AZC-09`).
- **À discuter** : choix de licence (`INS-12`) avant toute diffusion hors de la station.
