-- MED-22 : métadonnées de droits ; MED-20 : tempo détecté ou saisi ; MED-21 : miniature de pochette.
ALTER TABLE media ADD COLUMN isrc TEXT;
ALTER TABLE media ADD COLUMN label TEXT;
ALTER TABLE media ADD COLUMN bpm_detected INTEGER;
ALTER TABLE media ADD COLUMN bpm_manual INTEGER;

CREATE TABLE media_cover (
    media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE,
    image BLOB NOT NULL
);

-- Nouvelle analyse en tâche de fond : tempo, pochette et tags de droits des titres déjà importés.
UPDATE media SET revision = revision + 1;
