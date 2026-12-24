-- Conducteur du studio chargé depuis le portail (POR-11, POR-12) : ce qui a été chargé, pour signaler et recharger.
CREATE TABLE rundown_portal (
    rundown_id INTEGER PRIMARY KEY REFERENCES rundown(id) ON DELETE CASCADE,
    block_key TEXT NOT NULL,
    date TEXT NOT NULL,
    fingerprint TEXT NOT NULL,
    line_ids TEXT NOT NULL
);
ALTER TABLE rundown_item ADD COLUMN portal_line_id TEXT;
ALTER TABLE rundown_item ADD COLUMN portal_state TEXT;
ALTER TABLE rundown_item ADD COLUMN portal_screen_id TEXT;
