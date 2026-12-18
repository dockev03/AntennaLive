-- Copie de la médiathèque AzuraCast (AZC-03, ADR-39). Les cues sont gardés comme AzuraCast les donne, en ticks :
-- fade_out compté depuis la fin du fichier, les autres depuis le début. Un titre local supprimé détache la ligne.
CREATE TABLE azuracast_media (
    id INTEGER PRIMARY KEY,
    station TEXT NOT NULL,
    unique_id TEXT NOT NULL,
    remote_id INTEGER NOT NULL,
    path TEXT NOT NULL,
    title TEXT NOT NULL,
    artist TEXT,
    album TEXT,
    genre TEXT,
    length_ticks INTEGER,
    cue_in_ticks INTEGER,
    cue_out_ticks INTEGER,
    fade_out_ticks INTEGER,
    cross_start_next_ticks INTEGER,
    media_id INTEGER REFERENCES media(id) ON DELETE SET NULL,
    removed INTEGER NOT NULL DEFAULT 0 CHECK (removed IN (0, 1)),
    seen_at TEXT NOT NULL,
    UNIQUE (station, unique_id),
    UNIQUE (station, media_id)
);
CREATE INDEX azuracast_media_media ON azuracast_media(media_id);
