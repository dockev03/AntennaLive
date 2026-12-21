-- AUD-14 : traitement par catégorie (0 Aucun, 1 Voix, 2 Musique, 3 Pub) ; NULL = hérité de la parente, Aucun à la racine.
ALTER TABLE category ADD COLUMN processing INTEGER CHECK (processing BETWEEN 0 AND 3);
UPDATE category SET processing = 2 WHERE parent_id IS NULL AND name = 'Musiques' COLLATE NOCASE;
UPDATE category SET processing = 3 WHERE parent_id IS NULL AND name = 'Pubs' COLLATE NOCASE;
UPDATE category SET processing = 1 WHERE parent_id IS NULL AND name COLLATE NOCASE IN ('Chroniques', 'Flashs');

-- CW-13 : la case baisse les lecteurs A/B et les cartouches tant qu'elle joue.
ALTER TABLE cart_button ADD COLUMN ducks INTEGER NOT NULL DEFAULT 0 CHECK (ducks IN (0, 1));
