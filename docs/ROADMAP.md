# Roadmap

MVP = faire un direct complet au studio (58 fonctionnalités, charge ≈117). V1 = confort/fiabilité (64, ≈137). V2 = extras (50, ≈128). Complexité : 1 = quelques heures, 3 = quelques soirées, 5 = plusieurs semaines.

## MVP — lots dans l'ordre
Cocher `[x]` quand le lot est terminé (tests verts + démo).

- [ ] **L0 Socle** — solution + projets (ARCHITECTURE), DI/hosting, Serilog, SQLite WAL + migrations, CI build/test. `INS-01 INS-02 INS-03 INS-04 INS-05`
- [ ] **L1 Moteur audio** — Player, mixage, routage, fondus, pré-chargement, rééchantillonnage, ASIO + **WASAPI avancé depuis V1 pour dev sans X32** (`AUD-07`). `AUD-01..06`
- [ ] **L2 Médiathèque** — import, tags, catégories/couleurs, recherche, marqueurs, pré-écoute, analyse de fond. `MED-01..07`
- [ ] **L3 Conducteur** — lecteurs A/B, bandeau, compteur intro, heures estimées, enchaînements, modes Manuel/Assisté/Auto, DnD, PFL, mettre en tête, fin de titre, durée totale, joués. `CON-01..12`
- [ ] **L4 Cart wall** — grille, pages, états, modes, fondu à l'arrêt, DnD. `CW-01..06`
- [ ] **L5 Cartoucheur** — 4-8 cartouches, chargement, sortie dédiée, fader start, alertes de fin, lecture de secours. `CAR-01..06`
- [ ] **L6 X32** — simulateur **en premier**, OSC + statut, fader start/stop, affectation tranches, ON AIR micro. `X32-05 X32-01..04`
- [ ] **L7 Studio** — multi-écrans, tactile, horloge, compteur de parole, bouton panique. `PER-01 PER-02 ANI-01..03`
- [ ] **L8 Connecteurs** — mode autonome, OnAir-Desk (connecteur, track temps réel, ON AIR + webhooks, sécurité, dégradé). `AZC-01 OAD-01..05`
- [ ] **Recette MVP** — émission test d'1 h sur la X32 réelle, zéro blanc, fader start < 20 ms, coupure OnAir-Desk/réseau sans impact.

## V1 (ordre indicatif)
Heures fixes + avance/retard (`CON-13..20`) → loudness/silences/forme d'onde (`MED-08..10`, forme d'onde aussi sur lecteurs A/B) → AzuraCast (`AZC-02..06`) → fiabilité (`AUD-08..12`, `INS-06..11`) → OnAir-Desk V1 (`OAD-06..11`) → reste (`CW-07..12`, `CAR-07..09`, `X32-06..07`, `ANI-04..08`, `PER-03..07`, `MED-11..19`).

## V2
Voir `docs/features/*.md`, section V2. Hors périmètre actuel : `ANI-09`, `AZC-07`, `PER-12`, `INS-15` (Plus tard), `AZC-09` (Non), `INS-12` licence (À discuter).
