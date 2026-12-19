-- File d'attente par cartouche (CAR-07) : les éléments à jouer après le titre courant de cartridge_slot, dans l'ordre de position.
-- La file disparaît avec le titre supprimé de la médiathèque ; elle n'existe que pour une cartouche chargée (contrôlé à l'ajout).
CREATE TABLE cartridge_queue (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    slot INTEGER NOT NULL CHECK (slot BETWEEN 1 AND 8),
    position INTEGER NOT NULL,
    media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE
);

CREATE INDEX cartridge_queue_slot ON cartridge_queue(slot, position);

-- Boucle (CAR-09) et chargement automatique du suivant (CAR-08) : réglages de la cartouche, qui survivent à l'éjection du titre.
CREATE TABLE cartridge_option (
    slot INTEGER PRIMARY KEY CHECK (slot BETWEEN 1 AND 8),
    looping INTEGER NOT NULL DEFAULT 0 CHECK (looping IN (0, 1)),
    auto_next INTEGER NOT NULL DEFAULT 0 CHECK (auto_next IN (0, 1))
);
