-- Profils animateur du cart wall (CW-09) : sans compte ni droit, juste un nom qui regroupe des pages.
-- presenter_id n'a pas de REFERENCES (SQLite l'interdit avec une valeur par défaut non nulle quand les clés étrangères
-- sont actives) : la suppression en cascade passe par un déclencheur. Les pages existantes vont au profil « Studio ».
CREATE TABLE presenter (
    id INTEGER PRIMARY KEY,
    position INTEGER NOT NULL,
    name TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK (length(trim(name)) > 0)
);

INSERT INTO presenter(id, position, name) VALUES (1, 0, 'Studio');

ALTER TABLE cart_page ADD COLUMN presenter_id INTEGER NOT NULL DEFAULT 1;

CREATE TRIGGER presenter_delete_pages AFTER DELETE ON presenter
BEGIN
    DELETE FROM cart_page WHERE presenter_id = old.id;
END;

-- Gain de la case en dB, appliqué à la lecture après la normalisation (CW-11), et couleur de la case
-- (NULL = couleur de la catégorie du titre). Comme le mode et la voie, ils suivent la case.
ALTER TABLE cart_button ADD COLUMN gain_db REAL NOT NULL DEFAULT 0 CHECK (gain_db BETWEEN -24 AND 6);
ALTER TABLE cart_button ADD COLUMN color TEXT;
