-- MED-27 : versions d'une même œuvre (radio edit, version longue, remix) regroupées ; une œuvre a au moins deux titres.
CREATE TABLE media_work (
    id INTEGER PRIMARY KEY AUTOINCREMENT
);
ALTER TABLE media ADD COLUMN work_id INTEGER REFERENCES media_work(id) ON DELETE SET NULL;
CREATE INDEX media_work_id ON media(work_id) WHERE work_id IS NOT NULL;

-- MED-23 : couples écartés par l'utilisateur (« pas un doublon »), media_a < media_b.
CREATE TABLE media_not_duplicate (
    media_a INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
    media_b INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
    PRIMARY KEY (media_a, media_b),
    CHECK (media_a < media_b)
);
CREATE INDEX media_not_duplicate_b ON media_not_duplicate(media_b);
