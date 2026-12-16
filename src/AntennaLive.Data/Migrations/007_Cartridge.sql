-- Cartoucheur (CAR-01) : une ligne par cartouche affectée, numérotée de 1 à 8.
-- La sortie USB vit dans le réglage de routage, la tranche X32 (06a) et la file d'attente (CAR-07) viendront plus tard.
CREATE TABLE cartridge_slot (
    slot INTEGER PRIMARY KEY CHECK (slot BETWEEN 1 AND 8),
    media_id INTEGER REFERENCES media(id) ON DELETE SET NULL
);
