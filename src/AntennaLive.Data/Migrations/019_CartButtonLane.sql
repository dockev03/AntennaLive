-- Voie de lecture A à D (0 à 3, CW-07) et groupe exclusif (0 = aucun, 1 à 8, CW-12).
-- Comme le mode, elles suivent la case : changer le son d'une case les conserve. Les cases existantes restent
-- sur la voie A sans groupe, ce qui est le comportement d'avant.
ALTER TABLE cart_button ADD COLUMN lane INTEGER NOT NULL DEFAULT 0 CHECK (lane BETWEEN 0 AND 3);
ALTER TABLE cart_button ADD COLUMN exclusive_group INTEGER NOT NULL DEFAULT 0 CHECK (exclusive_group BETWEEN 0 AND 8);
