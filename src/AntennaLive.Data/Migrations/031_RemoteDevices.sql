-- ANI-10 : tablettes appairées. Seul le hash du jeton est gardé. Pas de clé étrangère : SQLite réutilise les identifiants,
-- le déclencheur retire donc l'accès en même temps que la page, avant qu'une nouvelle page ne puisse reprendre son numéro.
CREATE TABLE remote_device (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    token_hash TEXT NOT NULL UNIQUE,
    page_id INTEGER NOT NULL,
    created_utc_ticks INTEGER NOT NULL,
    expires_utc_ticks INTEGER
);
CREATE TRIGGER cart_page_remote_device AFTER DELETE ON cart_page
BEGIN
    DELETE FROM remote_device WHERE page_id = OLD.id;
END;
