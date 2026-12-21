-- AUD-17 : grille de temps détectée par l'analyse (tempo au centième, premier temps de mesure, fiabilité de 0 à 1).
ALTER TABLE media ADD COLUMN beat_bpm REAL;
ALTER TABLE media ADD COLUMN beat_anchor_ticks INTEGER;
ALTER TABLE media ADD COLUMN beat_confidence REAL;

-- Grille réglée à la main dans l'éditeur : jamais écrasée par une nouvelle analyse.
ALTER TABLE media ADD COLUMN beat_manual_bpm REAL;
ALTER TABLE media ADD COLUMN beat_manual_anchor_ticks INTEGER;

-- Nouvelle analyse en tâche de fond : grille et tempo corrigé (octave) des titres déjà importés.
UPDATE media SET revision = revision + 1;
