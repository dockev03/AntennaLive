-- Conducteurs enregistrés (CON-16) et lignes spéciales (CON-13). air_date : AAAA-MM-JJ, facultative.
CREATE TABLE rundown (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    air_date TEXT CHECK (air_date IS NULL OR air_date IS date(air_date)),
    modified_at TEXT NOT NULL
);

-- id : GUID choisi par l'application, stable d'un enregistrement à l'autre.
-- kind : 0 titre, 1 stop, 2 micro, 3 note, 4 commentaire. D'autres types suivront (11b), d'où l'absence de borne haute.
-- title, artist et duration_ticks restent lisibles si le média disparaît ; title porte le texte des lignes spéciales.
-- transition : 0 auto, 1 stop, 2 fondu, 3 coupe sèche. started_at : heure réelle de départ, nulle si la ligne n'est pas jouée.
CREATE TABLE rundown_item (
    id TEXT PRIMARY KEY NOT NULL,
    rundown_id INTEGER NOT NULL REFERENCES rundown(id) ON DELETE CASCADE,
    position INTEGER NOT NULL CHECK (position >= 0),
    kind INTEGER NOT NULL CHECK (kind >= 0),
    media_id INTEGER REFERENCES media(id) ON DELETE SET NULL,
    title TEXT NOT NULL,
    artist TEXT,
    duration_ticks INTEGER NOT NULL CHECK (duration_ticks >= 0),
    transition INTEGER NOT NULL CHECK (transition BETWEEN 0 AND 3),
    started_at TEXT,
    UNIQUE (rundown_id, position)
);
CREATE INDEX rundown_item_media ON rundown_item(media_id);
