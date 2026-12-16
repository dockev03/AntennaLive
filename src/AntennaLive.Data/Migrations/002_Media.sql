CREATE TABLE media (
    id INTEGER PRIMARY KEY,
    path TEXT NOT NULL,
    path_key TEXT NOT NULL UNIQUE,
    title TEXT NOT NULL,
    artist TEXT,
    album TEXT,
    year INTEGER,
    genre TEXT,
    duration_ticks INTEGER NOT NULL CHECK (duration_ticks > 0),
    category_id INTEGER REFERENCES category(id) ON DELETE SET NULL
);
CREATE INDEX media_category ON media(category_id);

WITH defaults(name, color) AS (
    VALUES ('Musiques', '#52E1BE'), ('Jingles', '#FFB86A'), ('Beds', '#75B9FF'),
           ('Pubs', '#FF8494'), ('Habillage', '#BEA1FF'), ('Flashs', '#FFDA70'),
           ('Chroniques', '#70D6FF'), ('Effets', '#F6A2DC')
)
INSERT INTO category(name, color)
SELECT name, color FROM defaults d
WHERE NOT EXISTS (
    SELECT 1 FROM category c WHERE c.parent_id IS NULL AND c.name = d.name COLLATE NOCASE
);
