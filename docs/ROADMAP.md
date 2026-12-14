# Roadmap

MVP = faire un direct complet au studio (58 fonctionnalités, charge ≈117). V1 = confort/fiabilité (64, ≈137). V2 = extras (50, ≈128). Complexité : 1 = quelques heures, 3 = quelques soirées, 5 = plusieurs semaines.

## MVP : sous-étapes dans l'ordre
Une sous-étape = une session = une PR (≤ 3 fonctionnalités). Cocher `[x]` une fois fusionnée. 🧠 = demande le modèle le plus capable (audio temps réel, threads, protocoles).

| | Étape | Contenu | IDs |
|---|---|---|---|
| [ ] | 00a | Solution, projets, DI, Serilog, CI build/test | INS-02 INS-04 INS-05 |
| [ ] | 00b | SQLite WAL + migrations + repositories | INS-01 INS-03 |
| [ ] | 01a 🧠 | Player + thread audio + WASAPI (dev sans X32, avancé de V1) | AUD-04 AUD-07 AUD-06 |
| [ ] | 01b 🧠 | ASIO X-USB, matrice de routage | AUD-01 AUD-02 |
| [ ] | 01c 🧠 | Pré-chargement, fondus / crossfades | AUD-03 AUD-05 |
| [ ] | 02a | Import, tags, catégories | MED-01 MED-02 MED-03 |
| [ ] | 02b | Recherche, pré-écoute, analyse de fond | MED-04 MED-06 MED-07 |
| [ ] | 02c | Marqueurs de lecture | MED-05 |
| [ ] | 03a | Lecteurs A/B, bandeau, compteur d'intro | CON-01 CON-02 CON-03 |
| [ ] | 03b 🧠 | Enchaînements, modes Manuel/Assisté/Auto, heures estimées | CON-05 CON-06 CON-04 |
| [ ] | 03c | Glisser-déposer, PFL, mettre en tête | CON-07 CON-08 CON-09 |
| [ ] | 03d | Fin de titre, durée totale, éléments joués | CON-10 CON-11 CON-12 |
| [ ] | 04a | Grille, pages, états de bouton | CW-01 CW-02 CW-03 |
| [ ] | 04b | Modes de bouton, fondu à l'arrêt, DnD | CW-04 CW-05 CW-06 |
| [ ] | 05a | Cartouches, chargement, sortie dédiée | CAR-01 CAR-02 CAR-03 |
| [ ] | 05b | Alertes de fin, lecture de secours | CAR-05 CAR-06 |
| [ ] | 06a 🧠 | Simulateur X32, OSC + statut, affectation tranches | X32-05 X32-01 X32-03 |
| [ ] | 06b 🧠 | Fader start (lecteurs + cartouches), ON AIR micro | X32-02 CAR-04 X32-04 |
| [ ] | 07a | Multi-écrans, tactile | PER-01 PER-02 |
| [ ] | 07b | Horloge, compteur de parole, bouton panique | ANI-01 ANI-02 ANI-03 |
| [ ] | 08a | Mode autonome, liaison sécurisée, mode dégradé | AZC-01 OAD-04 OAD-05 |
| [ ] | 08b 🔗 | Connecteur OnAir-Desk, track temps réel, ON AIR + webhooks | OAD-01 OAD-02 OAD-03 |
| [ ] | 09 | Recette MVP : 1 h sur X32 réelle, zéro blanc, fader start < 20 ms, coupure réseau sans impact | |

🔗 = nécessite une modification d'OnAir-Desk en parallèle (prompt fourni par Claude).

## V1 (ordre indicatif)
Heures fixes + avance/retard (`CON-13..20`) → loudness/silences/forme d'onde (`MED-08..10`, forme d'onde aussi sur lecteurs A/B) → AzuraCast (`AZC-02..06`) → fiabilité (`AUD-08..12`, `INS-06..11`) → OnAir-Desk V1 (`OAD-06..11`) → reste (`CW-07..12`, `CAR-07..09`, `X32-06..07`, `ANI-04..08`, `PER-03..07`, `MED-11..19`).

## V2
Voir `docs/features/*.md`, section V2. Hors périmètre actuel : `ANI-09`, `AZC-07`, `PER-12`, `INS-15` (Plus tard), `AZC-09` (Non), `INS-12` licence (À discuter).
