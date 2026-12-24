-- POR-04 : son d'un écran publicitaire du portail (élément du plan, fichier, place dans l'écran).
ALTER TABLE rundown_item ADD COLUMN ad_break_id TEXT;
ALTER TABLE rundown_item ADD COLUMN ad_break_media_id TEXT;
ALTER TABLE rundown_item ADD COLUMN ad_break_position INTEGER;
