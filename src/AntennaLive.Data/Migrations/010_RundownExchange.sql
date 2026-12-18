-- La même ligne peut être échangée entre deux conducteurs locaux (CON-16).
CREATE TABLE rundown_item_exchange (
    id TEXT NOT NULL,
    rundown_id INTEGER NOT NULL REFERENCES rundown(id) ON DELETE CASCADE,
    position INTEGER NOT NULL CHECK (position >= 0),
    kind INTEGER NOT NULL CHECK (kind >= 0),
    media_id INTEGER REFERENCES media(id) ON DELETE SET NULL,
    title TEXT NOT NULL,
    artist TEXT,
    duration_ticks INTEGER NOT NULL CHECK (duration_ticks >= 0),
    transition INTEGER NOT NULL CHECK (transition BETWEEN 0 AND 3),
    started_at TEXT,
    fixed_time TEXT CHECK (fixed_time IS NULL OR fixed_time IS time(fixed_time)),
    fixed_mode INTEGER CHECK ((fixed_mode IS NULL) = (fixed_time IS NULL) AND (fixed_mode IS NULL OR fixed_mode IN (0, 1))),
    source_path TEXT,
    PRIMARY KEY (rundown_id, id),
    UNIQUE (rundown_id, position)
);
INSERT INTO rundown_item_exchange (id, rundown_id, position, kind, media_id, title, artist,
    duration_ticks, transition, started_at, fixed_time, fixed_mode)
SELECT id, rundown_id, position, kind, media_id, title, artist,
    duration_ticks, transition, started_at, fixed_time, fixed_mode FROM rundown_item;
DROP TABLE rundown_item;
ALTER TABLE rundown_item_exchange RENAME TO rundown_item;
CREATE INDEX rundown_item_media ON rundown_item(media_id);
