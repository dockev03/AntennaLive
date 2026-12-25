-- POR-17 : écrans publicitaires commencés, écrits dès le départ du premier son. Un écran commencé ne repart jamais.
CREATE TABLE portal_started (
    item_id TEXT PRIMARY KEY NOT NULL,
    started_utc_ms INTEGER NOT NULL
);
