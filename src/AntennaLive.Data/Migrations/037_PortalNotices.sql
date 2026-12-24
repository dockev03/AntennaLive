-- POR-13 : « Vu » gardés jusqu'à la fin de la fenêtre, pour ne pas réafficher un message après un redémarrage.
CREATE TABLE portal_seen (
    message_id TEXT PRIMARY KEY NOT NULL,
    address TEXT NOT NULL,
    window_end_ms INTEGER NOT NULL,
    sent INTEGER NOT NULL DEFAULT 0
);

-- POR-15 : marqueurs à envoyer au portail. « ready » : libellé validé ou abandonné, le corps ne change plus.
CREATE TABLE portal_marker (
    event_id TEXT PRIMARY KEY NOT NULL,
    address TEXT NOT NULL,
    session TEXT NOT NULL,
    at_utc_ms INTEGER NOT NULL,
    label TEXT,
    ready INTEGER NOT NULL DEFAULT 0,
    rejection INTEGER
);
