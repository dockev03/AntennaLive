-- POR-05 : passages réels à envoyer au portail. Tout le corps envoyé est figé ici, un renvoi est donc toujours identique.
CREATE TABLE portal_play (
    event_id TEXT PRIMARY KEY NOT NULL,
    address TEXT NOT NULL,
    session TEXT NOT NULL,
    started_utc_ms INTEGER NOT NULL,
    heard_ms INTEGER,
    ended INTEGER NOT NULL DEFAULT 0,
    plan_item_id TEXT,
    media_id TEXT,
    media_position INTEGER,
    title TEXT,
    artist TEXT,
    isrc TEXT,
    source TEXT NOT NULL,
    rejection INTEGER
);
