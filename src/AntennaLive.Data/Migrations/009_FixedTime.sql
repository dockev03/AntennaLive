-- Heures fixes du conducteur (CON-14). fixed_time : heure locale HH:MM:SS ; fixed_mode : 0 dure, 1 souple.
-- Les deux sont nulles pour une ligne qui passe à son rang.
ALTER TABLE rundown_item ADD COLUMN fixed_time TEXT CHECK (fixed_time IS NULL OR fixed_time IS time(fixed_time));
ALTER TABLE rundown_item ADD COLUMN fixed_mode INTEGER
    CHECK ((fixed_mode IS NULL) = (fixed_time IS NULL) AND (fixed_mode IS NULL OR fixed_mode IN (0, 1)));
