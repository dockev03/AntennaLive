-- Sons du portail gardés en médiathèque : chroniques du plan et sons libres des conducteurs (POR-08, POR-10).
CREATE TABLE media_portal (
    media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE,
    plan_item_id TEXT,
    position INTEGER NOT NULL,
    sound_id TEXT NOT NULL,
    kind TEXT NOT NULL,
    item_label TEXT NOT NULL,
    intro TEXT,
    due_at_ms INTEGER,
    window_end_ms INTEGER,
    expires_at_ms INTEGER,
    active INTEGER NOT NULL
);
